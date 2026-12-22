using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rewind
{
    // Lobbies opened with a code (the core DLL makes them, see src/core/net) and the public matches
    // of cmr04.com, the community's stand-in for GameSpy.
    static class Online
    {
        // the same address as in src/core/config.h
        const string DefaultService = "https://rewind-lobby.cmr04rewind.workers.dev";
        public const string Community = "cmr04.com";

        // What the game keeps of the names given on its command line.
        public const int NameLength = 15, PasswordLength = 15;

        // How a typed code is written in the game, or null.
        public static string Code(string text)
        {
            string c = Regex.Replace(text ?? "", @"[\s-]", "").ToUpperInvariant();
            return Regex.IsMatch(c, "^(?=.*[2-9])[2-9A-HJKMNP-TV-Z]{6}$") ? c : null;
        }

        // The game accepts letters, digits, spaces and full stops.
        public static string Clean(string text, int length)
        {
            string c = Regex.Replace(text ?? "", "[^A-Za-z0-9 .]", "").Trim();
            return c.Length > length ? c.Substring(0, length).Trim() : c;
        }

        public enum Lobby { Open, Full, NotFound }

        // Asks the service before the game is started for nothing.
        public static Lobby Look(string service, string code)
        {
            string address = Environment.GetEnvironmentVariable("CMR04REWIND_SERVICE");
            if (string.IsNullOrEmpty(address)) address = string.IsNullOrEmpty(service) ? DefaultService : service;
            if (address == "") throw new InvalidOperationException(T.L("Il servizio delle lobby non è configurato.", "The lobby service is not set up."));
            try
            {
                Match m = Regex.Match(Encoding.ASCII.GetString(Web.Download(address.TrimEnd('/') + "/v1/lobby/" + code)), @"^open (\d+) (\d+)");
                if (!m.Success) throw new WebException(T.L("Risposta non riconosciuta dal servizio delle lobby.", "The lobby service gave an unknown answer."));
                return int.Parse(m.Groups[1].Value) < int.Parse(m.Groups[2].Value) ? Lobby.Open : Lobby.Full;
            }
            catch (WebException e) when (e.Response is HttpWebResponse && ((HttpWebResponse)e.Response).StatusCode == HttpStatusCode.NotFound) { return Lobby.NotFound; }
        }

        // What the core DLL writes while the game runs: "state code players error role".
        public static string StatePath { get { return Path.Combine(Path.GetTempPath(), "CMR04Rewind-lobby.txt"); } }

        public sealed class State
        {
            public string Phase = "off", Code, Error = "none";
            public int Players;
            public bool Hosting;
        }

        public static State Read()
        {
            var s = new State();
            try
            {
                using (var f = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f))
                {
                    string[] w = r.ReadToEnd().Split(' ');
                    int n;
                    if (w.Length < 4 || !int.TryParse(w[2], out n)) return s;
                    return new State { Phase = w[0], Code = Code(w[1]), Players = n, Error = w[3].Trim(), Hosting = w.Length > 4 && w[4].Trim() == "host" };
                }
            }
            catch (IOException) { return s; }  // not written yet, or being written
            catch (UnauthorizedAccessException) { return s; }
        }

        // ---- the public matches ----

        public sealed class Match_
        {
            public IPEndPoint Address;  // where it answers questions
            public string Name, Mode;
            public int Players, Most, Ping;
            public bool Password;
        }

        const int ListPort = 28910, Most = 64;
        const string Game = "cmr4pc", Secret = "t3F9f1";  // as in cmr4.exe

        public static List<Match_> Matches()
        {
            try { return Ask(Servers()); }
            catch (SocketException e) { throw new WebException(T.L("cmr04.com non risponde: ", "cmr04.com does not answer: ") + e.Message); }
        }

        // The list, asked the way the game does. The answer is scrambled with Sapphire II.
        static List<IPEndPoint> Servers()
        {
            var challenge = new byte[8];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(challenge);
            for (int i = 0; i < 8; i++) challenge[i] = (byte)(33 + challenge[i] % 90);
            var ask = new List<byte> { 0, 0, 0, 1, 3, 0, 0, 0, 0 };
            foreach (string name in new[] { Game, Game }) { ask.AddRange(Encoding.ASCII.GetBytes(name)); ask.Add(0); }
            ask.AddRange(challenge);
            ask.AddRange(new byte[] { 0, 0, 0, 0, 0, 0 });  // no filter, no fields, no options
            ask[0] = (byte)(ask.Count >> 8);
            ask[1] = (byte)ask.Count;

            byte[] a;
            using (var tcp = new TcpClient(AddressFamily.InterNetwork))
            {
                if (!tcp.ConnectAsync(Community, ListPort).Wait(5000)) throw new SocketException((int)SocketError.TimedOut);
                tcp.ReceiveTimeout = 5000;
                NetworkStream s = tcp.GetStream();
                s.Write(ask.ToArray(), 0, ask.Count);
                // it keeps the line open: the end is in the data
                a = new byte[0];
                var part = new byte[4096];
                List<IPEndPoint> list;
                while ((list = Unpack(a, challenge)) == null)
                {
                    int n = a.Length > 65536 ? 0 : s.Read(part, 0, part.Length);
                    if (n == 0) throw new IOException(T.L("cmr04.com ha dato una risposta incompleta.", "cmr04.com gave an incomplete answer."));
                    a = a.Concat(part.Take(n)).ToArray();
                }
                return list;
            }
        }

        // The addresses in an answer, or null while part of it is missing.
        internal static List<IPEndPoint> Unpack(byte[] a, byte[] challenge)
        {
            if (a.Length < 1) return null;
            int at = (a[0] ^ 0xEC) + 1;
            if (a.Length <= at) return null;
            int n = a[at++] ^ 0xEA;
            if (a.Length < at + n) return null;
            var key = (byte[])challenge.Clone();
            for (int i = 0; i < n; i++) key[i * Secret[i % Secret.Length] % 8] ^= (byte)(key[i % 8] ^ a[at + i]);
            byte[] p = new Sapphire(key).Decrypt(a, at + n);

            var list = new List<IPEndPoint>();
            int k = 6;                                              // this PC's address, the usual port
            if (p.Length < 7) return null;
            int port = p[4] << 8 | p[5];
            for (int names = p[k++]; names > 0; names--) if (!Skip(p, ref k, 1)) return null;
            if (k >= p.Length) return null;
            for (int values = p[k++]; values > 0; values--) if (!Skip(p, ref k, 0)) return null;
            while (list.Count < Most)
            {
                if (k + 5 > p.Length) return null;
                int flags = p[k];
                var ip = new IPAddress(new[] { p[k + 1], p[k + 2], p[k + 3], p[k + 4] });
                k += 5;
                if (ip.Equals(IPAddress.Broadcast)) break;
                int own = port;
                if ((flags & 0x10) != 0) { if (k + 2 > p.Length) return null; own = p[k] << 8 | p[k + 1]; k += 2; }
                k += ((flags & 0x02) != 0 ? 4 : 0) + ((flags & 0x20) != 0 ? 2 : 0) + ((flags & 0x08) != 0 ? 4 : 0);
                if (own != 0) list.Add(new IPEndPoint(ip, own));
            }
            return list;
        }

        static bool Skip(byte[] p, ref int k, int before)
        {
            k += before;
            while (k < p.Length && p[k] != 0) k++;
            return ++k <= p.Length;
        }

        // Each match describes itself. Those that do not answer cannot be entered either.
        internal static List<Match_> Ask(List<IPEndPoint> servers)
        {
            var found = new List<Match_>();
            byte[] ask = { 0xFE, 0xFD, 0, 82, 87, 78, 68, 0xFF, 0xFF, 0xFF };
            using (var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                udp.Bind(new IPEndPoint(IPAddress.Any, 0));
                udp.IOControl(-1744830452, new byte[4], null);  // SIO_UDP_CONNRESET: a closed port is not our error
                var clock = Stopwatch.StartNew();
                var b = new byte[2048];
                for (int round = 0; round < 3 && found.Count < servers.Count; round++)
                {
                    long sent = clock.ElapsedMilliseconds;
                    foreach (IPEndPoint to in servers.Where(x => found.All(m => !m.Address.Equals(x)))) udp.SendTo(ask, to);
                    for (long left; found.Count < servers.Count && (left = sent + 700 - clock.ElapsedMilliseconds) > 0;)
                    {
                        if (!udp.Poll((int)left * 1000, SelectMode.SelectRead)) break;
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        int n = udp.ReceiveFrom(b, ref from);
                        if (servers.Contains(from) && found.All(x => !x.Address.Equals(from)))
                        {
                            Match_ m = Describe(b, n);
                            if (m == null) continue;
                            m.Address = (IPEndPoint)from;
                            m.Ping = (int)(clock.ElapsedMilliseconds - sent);
                            found.Add(m);
                        }
                    }
                }
            }
            return found.OrderByDescending(m => m.Players).ThenBy(m => m.Ping).ToList();
        }

        internal static Match_ Describe(byte[] b, int n)
        {
            if (n < 7 || b[0] != 0) return null;
            string[] w = Encoding.GetEncoding(1252).GetString(b, 5, n - 5).Split('\0');
            var v = new Dictionary<string, string>();
            for (int i = 0; i + 1 < w.Length && w[i] != ""; i += 2) v[w[i]] = w[i + 1];
            string name, mode, text;
            int players, most;
            if (!v.TryGetValue("hostname", out name) || !v.TryGetValue("numplayers", out text) || !int.TryParse(text, out players) || !v.TryGetValue("maxplayers", out text) || !int.TryParse(text, out most)) return null;
            v.TryGetValue("gamemode", out mode);
            name = new string(name.Where(c => !char.IsControl(c)).Take(40).ToArray());
            return new Match_ { Name = name, Mode = mode ?? "", Players = players, Most = most, Password = v.TryGetValue("password", out text) && text == "1" };
        }

        // Sapphire II stream cipher, published by Michael Paul Johnson in the public domain.
        sealed class Sapphire
        {
            readonly byte[] c = new byte[256], key;
            byte sum, rotor, ratchet, avalanche, plain, cipher;
            int at;

            public Sapphire(byte[] key)
            {
                this.key = key;
                for (int i = 0; i < 256; i++) c[i] = (byte)i;
                for (int i = 255; i >= 0; i--) { int j = Below(i); byte t = c[i]; c[i] = c[j]; c[j] = t; }
                rotor = c[1]; ratchet = c[3]; avalanche = c[5]; plain = c[7]; cipher = c[sum];
            }

            int Below(int limit)
            {
                if (limit == 0) return 0;
                int mask = 1;
                while (mask < limit) mask = mask << 1 | 1;
                for (int tries = 1; ; tries++)
                {
                    sum = (byte)(c[sum] + key[at++]);
                    if (at >= key.Length) { at = 0; sum = (byte)(sum + key.Length); }
                    int u = mask & sum;
                    if (tries > 11) u %= limit;
                    if (u <= limit) return u;
                }
            }

            public byte[] Decrypt(byte[] data, int from)
            {
                var o = new byte[data.Length - from];
                for (int i = 0; i < o.Length; i++)
                {
                    byte b = data[from + i];
                    ratchet += c[rotor++];
                    byte t = c[cipher];
                    c[cipher] = c[ratchet];
                    c[ratchet] = c[plain];
                    c[plain] = c[rotor];
                    c[rotor] = t;
                    avalanche += c[t];
                    plain = (byte)(b ^ c[(byte)(c[avalanche] + c[rotor])] ^ c[c[(byte)(c[plain] + c[cipher] + c[ratchet])]]);
                    cipher = b;
                    o[i] = plain;
                }
                return o;
            }
        }
    }
}
