using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Rewind.Hd
{
    // CMR04 BIGF containers (.TBF textures): 'BIGF', u32 count, u32 header size, u32 alignment,
    // 20 bytes of tool signature, then per entry name[16], u32 size, u32 offset from the end of
    // the header. Data is padded to the alignment with '?'.
    sealed class BigFile
    {
        const int Head = 0x24, Entry = 24;
        public readonly List<string> Names = new List<string>();
        public readonly byte[] Signature = new byte[20];
        public readonly int Align;
        readonly byte[] data;
        readonly List<int> offsets = new List<int>(), sizes = new List<int>();

        public BigFile(string path)
        {
            data = File.ReadAllBytes(path);
            if (data.Length < Head || Encoding.ASCII.GetString(data, 0, 4) != "BIGF") throw new InvalidDataException(path + ": not a BIGF file");
            int count = BitConverter.ToInt32(data, 4), header = BitConverter.ToInt32(data, 8);
            Align = BitConverter.ToInt32(data, 12);
            Array.Copy(data, 0x10, Signature, 0, 20);
            for (int i = 0; i < count; i++)
            {
                int o = Head + i * Entry, n = 0;
                while (n < 16 && data[o + n] != 0) n++;
                Names.Add(Encoding.GetEncoding(28591).GetString(data, o, n));
                sizes.Add(BitConverter.ToInt32(data, o + 16));
                offsets.Add(header + BitConverter.ToInt32(data, o + 20));
            }
        }

        public byte[] Read(int i)
        {
            var o = new byte[sizes[i]];
            Array.Copy(data, offsets[i], o, 0, o.Length);
            return o;
        }

        // Writes a container entry by entry, in the order given, without holding it in memory.
        public sealed class Writer : IDisposable
        {
            readonly FileStream f;
            readonly byte[] signature;
            readonly int align, header;
            readonly List<string> names;
            readonly List<int> sizes = new List<int>(), offsets = new List<int>();
            long at;

            public Writer(string path, List<string> names, byte[] signature, int align)
            {
                this.names = names; this.signature = signature; this.align = align;
                header = Pad(Head + names.Count * Entry);
                f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                f.SetLength(header);
                f.Position = header;
            }

            int Pad(int n) { return (n + align - 1) / align * align; }

            // -> where the entry starts in the file.
            public long Add(byte[] blob)
            {
                long start = f.Position;
                offsets.Add((int)at);
                sizes.Add(blob.Length);
                f.Write(blob, 0, blob.Length);
                for (int i = blob.Length; i < Pad(blob.Length); i++) f.WriteByte((byte)'?');
                at += Pad(blob.Length);
                return start;
            }

            public void Dispose()
            {
                if (sizes.Count == names.Count)
                {
                    var h = new byte[header];
                    Encoding.ASCII.GetBytes("BIGF").CopyTo(h, 0);
                    BitConverter.GetBytes(names.Count).CopyTo(h, 4);
                    BitConverter.GetBytes(header).CopyTo(h, 8);
                    BitConverter.GetBytes(align).CopyTo(h, 12);
                    signature.CopyTo(h, 0x10);
                    for (int i = 0; i < names.Count; i++)
                    {
                        Encoding.GetEncoding(28591).GetBytes(names[i]).CopyTo(h, Head + i * Entry);
                        BitConverter.GetBytes(sizes[i]).CopyTo(h, Head + i * Entry + 16);
                        BitConverter.GetBytes(offsets[i]).CopyTo(h, Head + i * Entry + 20);
                    }
                    f.Position = 0;
                    f.Write(h, 0, header);
                }
                f.Dispose();
            }
        }
    }

    // NeFS 2.0 archives of DiRT Rally 2.0 (locations\*.nefs: the header is stored in the file).
    //
    // Header: 'NeFS', SHA-256, AES key as hex text, u32 header size, u32 version (0x20000), u32
    // item count; at 0x80 u16 volumes, u16 hash block size, then the offsets of parts 1, 6, 2, 7,
    // 3, 4, 5, 8.
    //   part 1  per item: u64 data offset, u32 index into part 2, u32 first block in part 4, u32 id
    //   part 2  per item: u32 parent id, u32 first child, u32 name offset in part 3, u32 size, u32 id
    //   part 3  names
    //   part 4  u32 per 64 KiB block: compressed size of the item up to and including that block
    //   part 6  per item: u8, u8, u16 flags (1 = file, deflate blocks)
    // A block whose compressed size equals its plain size is stored as is; the others are raw
    // deflate.
    //
    // Half of the archives (the locations added after release) have a protected header: its first
    // 0x80 bytes are an RSA block that the game opens with a 1024-bit modulus stored in
    // dirtrally2.exe (exponent 65537), and the rest of the header and every data block are AES-256
    // (ECB, blocks padded to 16 bytes) with the key written in those 0x80 bytes. The modulus is
    // looked up in the user's own executable; none is kept in this code.
    sealed class Nefs : IDisposable
    {
        public const int Block = 0x10000;
        readonly string path;
        readonly FileStream f;
        readonly byte[] header;
        readonly int part4;
        readonly ICryptoTransform aes;
        readonly Dictionary<string, long[]> files = new Dictionary<string, long[]>();  // path -> size, offset, first block

        public Nefs(string path, string exePath, string keyCache)
        {
            this.path = path;
            f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var intro = new byte[0x80];
            f.Read(intro, 0, 0x80);
            bool isProtected = Encoding.ASCII.GetString(intro, 0, 4) != "NeFS";
            if (isProtected) intro = OpenIntro(intro, exePath, keyCache);
            int size = BitConverter.ToInt32(intro, 0x64), version = BitConverter.ToInt32(intro, 0x68), count = BitConverter.ToInt32(intro, 0x6c);
            if (version != 0x20000) throw new InvalidDataException(path + ": NeFS version " + version.ToString("x") + " is not supported");
            header = new byte[size];
            f.Position = 0;
            f.Read(header, 0, size);
            if (isProtected)
            {
                var key = new byte[32];
                for (int i = 0; i < 32; i++) key[i] = Convert.ToByte(Encoding.ASCII.GetString(intro, 0x24 + i * 2, 2), 16);
                var a = Aes.Create();
                a.Mode = CipherMode.ECB;
                a.Padding = PaddingMode.None;
                a.Key = key;
                aes = a.CreateDecryptor();
                Array.Copy(intro, header, 0x80);
                Decrypt(header, 0x80, size - 0x80);
            }
            int p1 = BitConverter.ToInt32(header, 0x84), p6 = BitConverter.ToInt32(header, 0x88), p2 = BitConverter.ToInt32(header, 0x8c), p3 = BitConverter.ToInt32(header, 0x94);
            part4 = BitConverter.ToInt32(header, 0x98);
            var rows = new Dictionary<uint, object[]>();  // id -> parent, name, size, offset, first block, flags
            for (int i = 0; i < count; i++)
            {
                int a = p1 + i * 0x14, b = p2 + BitConverter.ToInt32(header, a + 8) * 0x14, n = p3 + BitConverter.ToInt32(header, b + 8), e = n;
                while (header[e] != 0) e++;
                rows[BitConverter.ToUInt32(header, a + 16)] = new object[] { BitConverter.ToUInt32(header, b), Encoding.GetEncoding(28591).GetString(header, n, e - n),
                    (long)BitConverter.ToUInt32(header, b + 12), BitConverter.ToInt64(header, a), (long)BitConverter.ToUInt32(header, a + 12), BitConverter.ToUInt16(header, p6 + i * 4 + 2) };
            }
            foreach (var row in rows)
            {
                if (((ushort)row.Value[5] & 1) == 0) continue;
                var parts = new List<string> { (string)row.Value[1] };
                uint cur = (uint)row.Value[0];
                while (rows.ContainsKey(cur) && (uint)rows[cur][0] != cur) { parts.Add((string)rows[cur][1]); cur = (uint)rows[cur][0]; }
                if (rows.ContainsKey(cur) && cur != row.Key) parts.Add((string)rows[cur][1]);
                parts.Reverse();
                files[string.Join("/", parts).ToLowerInvariant()] = new[] { (long)row.Value[2], (long)row.Value[3], (long)row.Value[4] };
            }
        }

        // Whole 16-byte blocks decrypted in place; a shorter tail is left as it is.
        void Decrypt(byte[] d, int at, int n)
        {
            n -= n % 16;
            if (n <= 0) return;
            var plain = new byte[n];
            lock (aes) aes.TransformBlock(d, at, n, plain, 0);
            Array.Copy(plain, 0, d, at, n);
        }

        static BigInteger Number(byte[] d, int at)
        {
            var b = new byte[129];  // one zero more: positive
            Array.Copy(d, at, b, 0, 128);
            return new BigInteger(b);
        }

        // The first 0x80 bytes of a protected archive, opened with the modulus found in the
        // executable: the 128 bytes there that turn them into a header starting with 'NeFS'.
        byte[] OpenIntro(byte[] sample, string exePath, string keyCache)
        {
            if (exePath == null || !File.Exists(exePath)) throw new InvalidDataException(path + ": dirtrally2.exe is needed to open this archive");
            var info = new FileInfo(exePath);
            string stamp = info.Length + ":" + info.LastWriteTimeUtc.Ticks;
            byte[] exe = File.ReadAllBytes(exePath);
            BigInteger c = Number(sample, 0);
            int found = -1;
            if (keyCache != null && File.Exists(keyCache))
            {
                string[] saved = File.ReadAllText(keyCache).Split(' ');
                if (saved.Length == 2 && saved[0] == stamp) found = int.Parse(saved[1]);
            }
            for (int off = 0; found < 0 && off + 128 <= exe.Length; off += 8)
            {
                if (exe[off + 127] < 0x80 || (exe[off] & 1) == 0) continue;
                int zeros = 0;
                for (int i = 0; i < 128; i++) if (exe[off + i] == 0) zeros++;
                if (zeros > 8) continue;  // a modulus looks like noise, code and tables do not
                BigInteger n = Number(exe, off);
                if (c < n && Starts(BigInteger.ModPow(c, 65537, n))) found = off;
            }
            if (found < 0) throw new InvalidDataException(path + ": not a NeFS archive this DiRT Rally 2.0 executable can open");
            if (keyCache != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(keyCache));
                File.WriteAllText(keyCache, stamp + " " + found);
            }
            byte[] o = BigInteger.ModPow(c, 65537, Number(exe, found)).ToByteArray(), intro = new byte[128];
            Array.Copy(o, intro, Math.Min(128, o.Length));
            if (Encoding.ASCII.GetString(intro, 0, 4) != "NeFS") throw new InvalidDataException(path + ": not a NeFS archive");
            return intro;
        }

        static bool Starts(BigInteger v)
        {
            byte[] b = v.ToByteArray();
            return b.Length >= 4 && b[0] == 'N' && b[1] == 'e' && b[2] == 'F' && b[3] == 'S';
        }

        // Paths ending with suffix (lower case, forward slashes).
        public IEnumerable<string> Find(string suffix) { return files.Keys.Where(p => p.EndsWith(suffix.ToLowerInvariant(), StringComparison.Ordinal)); }

        public Entry Open(string name) { long[] r = files[name.ToLowerInvariant()]; return new Entry(this, r[0], r[1], r[2]); }

        public void Dispose() { f.Dispose(); }

        // Random access to one file of the archive: only the blocks that are read get inflated.
        public sealed class Entry
        {
            readonly Nefs a;
            readonly long size, offset, first;
            readonly Dictionary<long, byte[]> cache = new Dictionary<long, byte[]>();
            readonly Queue<long> order = new Queue<long>();

            public Entry(Nefs a, long size, long offset, long first) { this.a = a; this.size = size; this.offset = offset; this.first = first; }

            byte[] BlockAt(long k)
            {
                byte[] hit;
                if (cache.TryGetValue(k, out hit)) return hit;
                int want = (int)Math.Min(Block, size - k * Block);
                byte[] raw;
                lock (a.f)
                {
                    if (first == 0xFFFFFFFF)
                    {
                        raw = new byte[want];
                        a.f.Position = offset + k * Block;
                        a.f.Read(raw, 0, want);
                    }
                    else
                    {
                        long end = BitConverter.ToUInt32(a.header, a.part4 + (int)(first + k) * 4), start = k > 0 ? BitConverter.ToUInt32(a.header, a.part4 + (int)(first + k - 1) * 4) : 0;
                        raw = new byte[end - start];
                        a.f.Position = offset + start;
                        a.f.Read(raw, 0, raw.Length);
                    }
                }
                if (a.aes != null) a.Decrypt(raw, 0, raw.Length);
                if (raw.Length != want)
                {   // raw deflate; whatever follows it (padding to whole AES blocks) is not read
                    var plain = new byte[want];
                    using (var z = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress))
                        for (int got = 0, n; got < want && (n = z.Read(plain, got, want - got)) > 0;) got += n;
                    raw = plain;
                }
                if (cache.Count >= 96) cache.Remove(order.Dequeue());
                cache[k] = raw;
                order.Enqueue(k);
                return raw;
            }

            public byte[] Read(long pos, int n)
            {
                n = (int)Math.Max(0, Math.Min(n, size - pos));
                var o = new byte[n];
                for (int done = 0; done < n;)
                {
                    long p = pos + done;
                    byte[] b = BlockAt(p / Block);
                    int take = Math.Min(n - done, b.Length - (int)(p % Block));
                    Array.Copy(b, (int)(p % Block), o, done, take);
                    done += take;
                }
                return o;
            }
        }
    }

    // A texture of a DR2 location: where its largest mip level is.
    sealed class Dr2Texture
    {
        public string Name, Pack, Format;
        public int Width, Height;
        public long Offset, Size;
    }

    // Textures of a DiRT Rally 2.0 location, read straight from the user's installation. Nothing
    // is extracted to disk except a small index (texture name -> place in the archive) kept in
    // the cache folder, so later runs do not walk the containers again.
    //
    // The containers are PSSG files of the EGO engine (big-endian): 'PSSG', u32 size, u32
    // attribute name count, u32 node name count, then per node name: u32 id, u32 length, name, u32
    // attribute count and that many (u32 id, u32 length, name). A node: u32 name id, u32 size of
    // what follows, u32 size of the attributes, the attributes (u32 id, u32 size, value), then
    // either child nodes or raw data. Textures: TEXTURE (id, width, height, texelFormat) >
    // TEXTUREIMAGEBLOCK > TEXTUREIMAGEBLOCKDATA, the mip chain from the largest level.
    sealed class Dr2Location : IDisposable
    {
        // containers of a location that hold textures: terrain and road, objects, vegetation, grass
        static readonly string[] Packs = { "tracksplit.pssg", "patchup_ot.pssg", "treestextures.pssg", "ground_cover.pssg" };
        static readonly HashSet<string> Leaves = new HashSet<string> { "TEXTUREIMAGEBLOCKDATA", "DATABLOCKDATA", "INDEXSOURCEDATA", "SHADERINPUT", "TRANSFORM",
            "BOUNDINGBOX", "INVERSEBINDMATRIX", "SHADERPROGRAMCODEBLOCK", "USERDATA", "WEIGHTS", "KEYS", "CONSTANTCHANNEL", "MODIFIERNETWORKINSTANCEUNIQUEMODIFIERINPUT" };

        public readonly Dictionary<string, Dr2Texture> Textures = new Dictionary<string, Dr2Texture>();
        readonly Nefs archive;
        readonly Dictionary<string, Nefs.Entry> open = new Dictionary<string, Nefs.Entry>();

        public Dr2Location(string dr2Dir, string location, string cacheDir)
        {
            string path = Path.Combine(dr2Dir, "locations", location + ".nefs");
            if (!File.Exists(path)) throw new FileNotFoundException(path + ": location archive not found in the DiRT Rally 2.0 folder");
            Directory.CreateDirectory(cacheDir);
            archive = new Nefs(path, Path.Combine(dr2Dir, "dirtrally2.exe"), Path.Combine(cacheDir, "dirtrally2.key.txt"));
            var info = new FileInfo(path);
            string stamp = info.Length + ":" + info.LastWriteTimeUtc.Ticks, index = Path.Combine(cacheDir, location + ".index.txt");
            string[] lines = File.Exists(index) ? File.ReadAllLines(index) : new string[0];
            if (lines.Length > 0 && lines[0] == stamp)
            {
                foreach (string l in lines.Skip(1))
                {
                    string[] v = l.Split('\t');
                    Textures[v[0]] = new Dr2Texture { Name = v[0], Pack = v[1], Format = v[2], Width = int.Parse(v[3]), Height = int.Parse(v[4]), Offset = long.Parse(v[5]), Size = long.Parse(v[6]) };
                }
                return;
            }
            foreach (string pack in Packs)
                foreach (string inner in archive.Find("/" + pack).OrderBy(p => p.Length).Take(1))
                    foreach (Dr2Texture t in ReadPssg(archive.Open(inner)))
                        if (t.Size > 0 && t.Width > 4 && !Textures.ContainsKey(t.Name)) { t.Pack = inner; Textures[t.Name] = t; }
            File.WriteAllLines(index, new[] { stamp }.Concat(Textures.Values.Select(t => string.Join("\t", t.Name, t.Pack, t.Format, t.Width, t.Height, t.Offset, t.Size))));
        }

        public void Dispose() { archive.Dispose(); }

        static uint Be(byte[] d, int at) { return (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]); }

        static List<Dr2Texture> ReadPssg(Nefs.Entry src)
        {
            if (Encoding.ASCII.GetString(src.Read(0, 4)) != "PSSG") throw new InvalidDataException("not a PSSG file");
            byte[] h = src.Read(4, 12);
            uint nodeNames = Be(h, 8);
            long o = 16;
            Dictionary<uint, string> nodes = new Dictionary<uint, string>(), attrs = new Dictionary<uint, string>();
            for (uint i = 0; i < nodeNames; i++)
            {
                h = src.Read(o, 8);
                int len = (int)Be(h, 4);
                nodes[Be(h, 0)] = Encoding.ASCII.GetString(src.Read(o + 8, len));
                o += 8 + len;
                uint na = Be(src.Read(o, 4), 0);
                o += 4;
                for (uint k = 0; k < na; k++)
                {
                    h = src.Read(o, 8);
                    len = (int)Be(h, 4);
                    attrs[Be(h, 0)] = Encoding.ASCII.GetString(src.Read(o + 8, len));
                    o += 8 + len;
                }
            }
            var found = new List<Dr2Texture>();
            var stack = new Stack<long>();
            stack.Push(o);
            Dr2Texture cur = null;
            while (stack.Count > 0)
            {
                o = stack.Pop();
                h = src.Read(o, 12);
                string name;
                nodes.TryGetValue(Be(h, 0), out name);
                long astart = o + 12, aend = astart + Be(h, 8), end = o + 8 + Be(h, 4);
                if (name == "TEXTURE" || name == "CUBEMAPTEXTURE")
                {
                    cur = new Dr2Texture { Name = "", Format = "" };
                    byte[] raw = src.Read(astart, (int)(aend - astart));
                    for (int p = 0; p + 8 <= raw.Length;)
                    {
                        string key;
                        attrs.TryGetValue(Be(raw, p), out key);
                        int len = (int)Be(raw, p + 4);
                        bool text = len > 4 && Be(raw, p + 8) == len - 4;
                        string s = text ? Encoding.GetEncoding(28591).GetString(raw, p + 12, len - 4) : null;
                        int v = len == 4 ? (int)Be(raw, p + 8) : 0;
                        if (key == "id" && text) cur.Name = s.ToLowerInvariant();
                        else if (key == "texelFormat" && text) cur.Format = s.ToLowerInvariant().Replace("_srgb", "");
                        else if (key == "width") cur.Width = v;
                        else if (key == "height") cur.Height = v;
                        p += 8 + len;
                    }
                    found.Add(cur);
                }
                else if (name == "TEXTUREIMAGEBLOCKDATA")
                {
                    if (cur != null && cur.Size == 0) { cur.Offset = aend; cur.Size = end - aend; }
                    continue;
                }
                if (name == null || Leaves.Contains(name)) continue;
                var kids = new List<long>();
                for (long p = aend; p + 12 <= end;)
                {
                    h = src.Read(p, 12);
                    long size = Be(h, 4);
                    if (!nodes.ContainsKey(Be(h, 0)) || p + 8 + size > end || Be(h, 8) > size) break;
                    kids.Add(p);
                    p += 8 + size;
                }
                for (int i = kids.Count - 1; i >= 0; i--) stack.Push(kids[i]);
            }
            return found;
        }

        // name: with or without ".tga". -> the key in Textures, or null.
        public string Find(string name)
        {
            name = name.ToLowerInvariant();
            return Textures.ContainsKey(name) ? name : Textures.ContainsKey(name + ".tga") ? name + ".tga" : null;
        }

        // The largest mip level: RGBA for block formats, grey for 8-bit masks.
        public Pic Image(string key)
        {
            Dr2Texture t = Textures[key];
            Nefs.Entry f;
            lock (open)
                if (!open.TryGetValue(t.Pack, out f)) open[t.Pack] = f = archive.Open(t.Pack);
            int w = t.Width, h = t.Height;
            lock (f)
            {
                if (t.Format == "u8") return new Pic(w, h, 1, f.Read(t.Offset, w * h));
                if (t.Format == "u8x4") return new Pic(w, h, 4, f.Read(t.Offset, w * h * 4));
                if (t.Format != "dxt1" && t.Format != "dxt3" && t.Format != "dxt5" && t.Format != "bc7") throw new InvalidDataException(key + ": texel format " + t.Format + " is not supported");
                int blocks = (w + 3) / 4 * ((h + 3) / 4) * (t.Format == "dxt1" ? 8 : 16);
                return Dds.Decode(f.Read(t.Offset, blocks), 0, w, h, t.Format);
            }
        }
    }
}
