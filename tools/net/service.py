"""A stand-in for online/worker.js on this PC, for the tests of src/core/net (standard library only).
    python tools/net/service.py PORT [DROP]     DROP: cuts every socket once after so many seconds"""
import asyncio, base64, hashlib, re, secrets, struct, sys, time
from urllib.parse import urlsplit, parse_qs

LETTERS = '23456789ABCDEFGHJKMNPQRSTVWXYZ'
lobbies, MAX = {}, 8
stats = dict(text=0, binary=0)


class Player:
    def __init__(s, writer, id): s.w, s.id, s.cand = writer, id, ''
    def send(s, d):
        op, d = (1, d.encode()) if isinstance(d, str) else (2, bytes(d))
        n = len(d)
        s.w.write(bytes([0x80 | op]) + (bytes([n]) if n < 126 else b'\x7e' + struct.pack('>H', n)) + d)


async def frame(r):
    a, b = await r.readexactly(2)
    n = b & 127
    if n == 126: n = struct.unpack('>H', await r.readexactly(2))[0]
    elif n == 127: n = struct.unpack('>Q', await r.readexactly(8))[0]
    m = await r.readexactly(4) if b & 128 else b'\0' * 4
    d = await r.readexactly(n)
    return a >> 7, a & 15, bytes(c ^ m[i & 3] for i, c in enumerate(d))


async def client(r, w):
    head = (await r.readuntil(b'\r\n\r\n')).decode('latin1')
    u = urlsplit(head.split()[1])
    q = {k: v[0] for k, v in parse_qs(u.query).items()}
    key = re.search(r'(?im)^sec-websocket-key:\s*(\S+)', head)
    part = u.path.strip('/').split('/')

    def refuse(status, body=''):
        w.write(f'HTTP/1.1 {status} X\r\nContent-Length: {len(body)}\r\nConnection: close\r\n\r\n{body}'.encode()); w.close()
    l = None
    if part[1] == 'lobby':
        l = lobbies.get(part[2])
        return refuse(200, f'open {len(l["p"])} {MAX}\n') if l and 0 in l['p'] else refuse(404)
    if part[1] == 'host':
        code = q.get('code')
        if code:
            l = lobbies.setdefault(code, dict(code=code, token=q['token'], port=q['port'], p={}, last=0))
            if l['token'] != q['token']: return refuse(409)
        else:
            code = ''.join(secrets.choice(LETTERS) for _ in range(5)) + '7'
            l = lobbies[code] = dict(code=code, token=secrets.token_hex(8), port=q['port'], p={}, last=0)
        id = 0
    else:
        l = lobbies.get(part[2])
        if not l or not l['p']: return refuse(404)
        if 'token' in q:
            if q['token'] != l['token']: return refuse(404)
            id = int(q['id'])
        else:
            if 0 not in l['p']: return refuse(404)
            if len(l['p']) >= MAX: return refuse(409)
            l['last'] += 1; id = l['last']
    accept = base64.b64encode(hashlib.sha1((key.group(1) + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').encode()).digest()).decode()
    w.write(f'HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n'.encode())
    me = l['p'][id] = Player(w, id)
    me.send(f'lobby {l["code"]} {id} {l["token"]} {l["port"]}')
    for p in list(l['p'].values()):
        if (p.id == 0) != (id == 0):
            me.send(f'cand {p.id}{p.cand}'); p.send(f'cand {id}')
    bye, whole = False, b''
    try:
        while True:
            fin, op, d = await frame(r)
            if op == 8: break
            whole += d
            if not fin: continue
            d, whole = whole, b''
            if op == 2 or (op == 0 and False):
                stats['binary'] += 1
                i, to = 0, {}
                while i + 3 <= len(d):
                    n = d[i + 1] | d[i + 2] << 8
                    if (d[i] == 0) != (id == 0): to.setdefault(d[i], bytearray()).extend(bytes([id]) + d[i + 1:i + 3 + n])
                    i += 3 + n
                for k, v in to.items():
                    if k in l['p']: l['p'][k].send(v)
            else:
                stats['text'] += 1
                t = d.decode()
                if t == 'ping': me.send('pong')
                elif t == 'bye': bye = True; break
                elif t.startswith('cand'):
                    me.cand = t[4:]
                    for p in l['p'].values():
                        if (p.id == 0) != (id == 0): p.send(f'cand {id}{me.cand}')
    except (asyncio.IncompleteReadError, ConnectionError):
        pass
    if l['p'].get(id) is me:
        del l['p'][id]
        for p in list(l['p'].values()):
            if id == 0: p.send('left 0' if bye else 'away')
            elif p.id == 0: p.send(f'{"left" if bye else "gone"} {id}')
        if not l['p']: lobbies.pop(l['code'], None)
    w.close()
    print(time.strftime('%X'), 'player', id, 'out', 'bye' if bye else 'dropped', stats, flush=True)


async def main():
    s = await asyncio.start_server(client, '127.0.0.1', int(sys.argv[1]))
    if len(sys.argv) > 2:
        await asyncio.sleep(float(sys.argv[2]))
        print('cutting every socket', flush=True)
        for l in list(lobbies.values()):
            for p in list(l['p'].values()): p.w.transport.abort()
    await s.serve_forever()

asyncio.run(main())
