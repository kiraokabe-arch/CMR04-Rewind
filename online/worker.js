// Lobbies of CMR04 Rewind: hands out the codes, tells the players each other's addresses and,
// for those whose routers do not let them through, passes the game's data along.
// One Durable Object per lobby. Nothing is stored: a lobby is its open sockets.
//
//   GET /v1/lobby/CODE              "open PLAYERS MAX" or 404
//   WS  /v1/host?port=N             opens a lobby (with &code=&token= takes it back after a drop)
//   WS  /v1/join/CODE               enters it (with ?id=&token= likewise)
//
// Text from the service:  lobby CODE ID TOKEN PORT | cand ID IP:PORT... | left ID | gone ID | away | back
// Text to the service:    cand IP:PORT... | bye | ping
// Binary, both ways:      records of player (1 byte), length (2, little endian), data
import { DurableObject } from "cloudflare:workers";

const LETTERS = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
const CODE = /^(?=.*[2-9])[2-9A-HJKMNP-TV-Z]{6}$/;
const TOKEN = /^[0-9a-f]{16}$/;
const MAX_PLAYERS = 8;
const MAX_TEXT = 512, MAX_BINARY = 16384;
const RELAY_PER_SECOND = 90;       // messages of one player
const RELAY_PER_LOBBY = 700000;    // about a third of what the free plan gives in a day

function random(bytes) { return crypto.getRandomValues(new Uint8Array(bytes)); }

function newCode() {
  for (;;) {
    // 240 = 8 * 30: no letter comes up more often than another
    const c = [...random(24)].filter((b) => b < 240).slice(0, 6).map((b) => LETTERS[b % 30]).join("");
    if (CODE.test(c)) return c;
  }
}

function port(text) {
  const n = Number(text);
  return Number.isInteger(n) && n > 0 && n < 65536 ? n : 30000;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const part = url.pathname.split("/").slice(1);
    if (request.method !== "GET" || part[0] !== "v1") return new Response("CMR04 Rewind lobbies\n", { status: part[0] ? 404 : 200 });
    // nobody plays by asking this often: it is someone trying codes (env.LIMIT: see wrangler.toml)
    if (env.LIMIT && !(await env.LIMIT.limit({ key: request.headers.get("CF-Connecting-IP") || "?" })).success)
      return new Response("too many requests\n", { status: 429 });
    const socket = request.headers.get("Upgrade") === "websocket";
    const lobby = (code) => env.LOBBY.get(env.LOBBY.idFromName(code));
    const ask = (code, path) => lobby(code).fetch(new Request("https://lobby/" + path, request));
    if (part[1] === "lobby" && CODE.test(part[2] || "")) return lobby(part[2]).fetch("https://lobby/look");
    if (!socket) return new Response("not found\n", { status: 404 });
    if (part[1] === "host") {
      const code = url.searchParams.get("code"), token = url.searchParams.get("token");
      const p = port(url.searchParams.get("port"));
      if (code !== null) {
        if (!CODE.test(code) || !TOKEN.test(token || "")) return new Response("not found\n", { status: 404 });
        return ask(code, `host?code=${code}&port=${p}&token=${token}`);
      }
      for (let i = 0; i < 4; i++) {
        const c = newCode();
        const answer = await ask(c, `host?code=${c}&port=${p}`);
        if (answer.status !== 409) return answer;  // the code was taken: another one
      }
      return new Response("busy\n", { status: 503 });
    }
    if (part[1] === "join" && CODE.test(part[2] || "")) return ask(part[2], "join" + url.search);
    return new Response("not found\n", { status: 404 });
  },
};

export class Lobby extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    // answered without waking the object up
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong"));
    this.relayed = 0;
    this.rates = new Map();
  }

  // the players: { id, socket, code, token, port, cand }
  players() {
    return this.ctx.getWebSockets().filter((s) => s.readyState === 1).map((socket) => ({ socket, ...socket.deserializeAttachment() }));
  }

  fetch(request) {
    const url = new URL(request.url);
    const players = this.players(), first = players[0];
    const refuse = (status, text) => new Response(text + "\n", { status });
    if (url.pathname === "/look") return players.some((p) => p.id === 0) ? new Response(`open ${players.length} ${MAX_PLAYERS}\n`) : refuse(404, "not found");
    const token = url.searchParams.get("token");
    let me;
    if (url.pathname === "/host") {
      if (first && (!token || token !== first.token)) return refuse(409, "taken");
      me = { id: 0, code: url.searchParams.get("code"), port: port(url.searchParams.get("port")),
             token: token || [...random(8)].map((b) => b.toString(16).padStart(2, "0")).join("") };
    } else {
      if (!first) return refuse(404, "not found");
      if (token !== null) {
        const id = Number(url.searchParams.get("id"));
        if (token !== first.token || !Number.isInteger(id) || id < 1 || id > 200) return refuse(404, "not found");
        me = { ...first, id };
      } else {
        if (!players.some((p) => p.id === 0)) return refuse(404, "not found");
        if (players.length >= MAX_PLAYERS) return refuse(409, "full");
        // a number is not used again while someone who had it may still be linked
        this.last = Math.max(this.last || 0, ...players.map((p) => p.id)) + 1;
        if (this.last > 200) this.last = [...Array(200).keys()].map((i) => i + 1).find((i) => !players.some((p) => p.id === i));
        me = { ...first, id: this.last };
      }
    }
    for (const p of players) if (p.id === me.id) p.socket.close(4000, "replaced");
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server);
    const attachment = { id: me.id, code: me.code, token: me.token, port: me.port, cand: "" };
    server.serializeAttachment(attachment);
    server.send(`lobby ${me.code} ${me.id} ${me.token} ${me.port}`);
    for (const p of players) {
      if (p.id === me.id || (p.id === 0) === (me.id === 0)) continue;  // players only link to the host
      server.send(`cand ${p.id}${p.cand}`);
      p.socket.send(`cand ${me.id}`);
      if (me.id === 0) p.socket.send("back");
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(socket, message) {
    const me = socket.deserializeAttachment();
    if (typeof message === "string") {
      if (message.length > MAX_TEXT) return socket.close(1009, "too long");
      if (message === "bye") return this.leave(socket, me, true);
      if (!/^cand( \d{1,3}(\.\d{1,3}){3}:\d{1,5}){0,8}$/.test(message)) return;
      me.cand = message.slice(4);
      socket.serializeAttachment(me);
      for (const p of this.players()) if ((p.id === 0) !== (me.id === 0)) p.socket.send(`cand ${me.id}${me.cand}`);
      return;
    }
    if (message.byteLength > MAX_BINARY || !this.allowed(me.id)) return;
    const data = new Uint8Array(message), to = new Map();
    for (let i = 0; i + 3 <= data.length; ) {
      const size = data[i + 1] | (data[i + 2] << 8), end = i + 3 + size;
      if (end > data.length) return;
      if ((data[i] === 0) !== (me.id === 0)) {
        if (!to.has(data[i])) to.set(data[i], []);
        const record = data.slice(i, end);
        record[0] = me.id;
        to.get(data[i]).push(record);
      }
      i = end;
    }
    if (!to.size) return;
    for (const p of this.players()) {
      const records = to.get(p.id);
      if (!records) continue;
      const out = new Uint8Array(records.reduce((n, r) => n + r.length, 0));
      let at = 0;
      for (const r of records) { out.set(r, at); at += r.length; }
      p.socket.send(out);
    }
  }

  allowed(id) {
    const second = Math.floor(Date.now() / 1000);
    const r = this.rates.get(id);
    if (!r || r.second !== second) this.rates.set(id, { second, n: 1 });
    else if (++r.n > RELAY_PER_SECOND) return false;
    return ++this.relayed <= RELAY_PER_LOBBY;
  }

  webSocketClose(socket) { this.leave(socket, socket.deserializeAttachment(), false); }
  webSocketError(socket) { this.leave(socket, socket.deserializeAttachment(), false); }

  // A host who leaves on purpose ends the lobby; after a mere drop the players stay and wait.
  leave(socket, me, bye) {
    try { socket.close(1000, "bye"); } catch {}
    const others = this.players().filter((p) => p.socket !== socket);
    if (others.some((p) => p.id === me.id)) return;  // replaced by a newer socket
    for (const p of others) {
      if (me.id === 0) {
        p.socket.send(bye ? "left 0" : "away");
        if (bye) p.socket.close(1000, "closed");
      } else if (p.id === 0) {
        p.socket.send(`${bye ? "left" : "gone"} ${me.id}`);
      }
    }
  }
}
