// Receptor do Google (controle pelo celular / código da TV). Fonte do main.mjs:
//   npm ci && npm run build
// Reconstruído em 12/12/2026 a partir do main.mjs 0.6.0 (o main.src.mjs original tinha se perdido).
// Fala com o Audial por stdin/stdout, uma mensagem JSON por linha.
import readline from 'node:readline';
import YouTubeCastReceiver, {
  Player,
  DataStore,
  DefaultLogger,
  PLAYER_STATUSES
} from 'yt-cast-receiver';

const send = (message) => process.stdout.write(JSON.stringify(message) + '\n');

// stdout é o canal com o Audial: nada de log solto nele
console.log = console.warn = console.error = () => {};

let nextId = 0;
const pending = new Map();
let state = { position: 0, duration: 0, volume: 80, status: 'Idle' };

function rpc(method, args = {}) {
  if (pending.size >= 32) {
    return Promise.reject(Error('busy'));
  }
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      pending.delete(id);
      reject(Error('timeout'));
    }, 55000);
    pending.set(id, { resolve, reject, timer });
    send({ type: 'rpc', id, method, args });
  });
}

class AudialPlayer extends Player {
  async doPlay(video, position) {
    return /^[A-Za-z0-9_-]{11}$/.test(video.id) ? !!(await rpc('play', { videoId: video.id, position })) : false;
  }
  async doPause() { return !!(await rpc('pause')); }
  async doResume() { return !!(await rpc('resume')); }
  async doStop() { return !!(await rpc('stop')); }
  async doSeek(position) { return !!(await rpc('seek', { position })); }
  async doSetVolume(volume) { return !!(await rpc('volume', { level: volume.muted ? 0 : volume.level })); }
  async doGetVolume() { return { level: state.volume, muted: state.volume === 0 }; }
  async doGetPosition() { return state.position; }
  async doGetDuration() { return state.duration; }
}

// O pareamento fica guardado pelo Audial (DPAPI), não em arquivo solto
class AudialDataStore extends DataStore {
  async get(key) { return await rpc('storeGet', { key }); }
  async set(key, value) { await rpc('storeSet', { key, value }); }
}

const player = new AudialPlayer();
const logger = new DefaultLogger();
logger.setLevel('none');

// Porta do DIAL (a padrão do yt-cast-receiver): a regra de firewall do Audial libera só ela (TCP) e o SSDP (UDP 1900).
// Se mudar aqui, mude também em ReceiverFirewall.DialPort.
const DIAL_PORT = 3000;

// O main.mjs 0.6.0 passava screenName/brand/model/screenApp/resetPlayerOnDisconnectPolicy soltos no objeto, onde o
// yt-cast-receiver 2.x não lê: valiam os padrões dele. Ficam os padrões, para o receptor continuar igual para quem já
// pareou; só o logger, a porta e o armazenamento são passados.
const receiver = new YouTubeCastReceiver(player, {
  dial: { port: DIAL_PORT },
  logLevel: 'none',
  logger,
  dataStore: new AudialDataStore()
});
const pairingCodeService = receiver.getPairingCodeRequestService.bind(receiver);

const reportSenders = () => send({
  type: 'connected',
  count: receiver.connectedSenders.length,
  senders: receiver.connectedSenders.map((s) => ({ name: s.name || '', brand: s.device?.brand || '', model: s.device?.model || '' }))
});
receiver.on('senderConnect', reportSenders);
receiver.on('senderDisconnect', reportSenders);
receiver.on('error', () => send({ type: 'error', message: 'A conexão com o Google falhou. Desative e tente novamente.' }));
receiver.on('terminate', () => {
  send({ type: 'error', message: 'O receptor foi desconectado. Ative novamente.' });
  process.exitCode = 1;
});

let lastStatus, lastVolume, lastPosition = 0;
readline.createInterface({ input: process.stdin, crlfDelay: Infinity }).on('line', async (line) => {
  try {
    if (line.length > 131072) {
      return;
    }
    const message = JSON.parse(line);
    if (message.type === 'reply') {
      const call = pending.get(message.id);
      if (call) {
        clearTimeout(call.timer);
        pending.delete(message.id);
        message.ok ? call.resolve(message.result) : call.reject(Error('native failed'));
      }
      return;
    }
    if (message.type === 'state') {
      state = message.state;
      const status = {
        Playing: PLAYER_STATUSES.PLAYING,
        Paused: PLAYER_STATUSES.PAUSED,
        Loading: PLAYER_STATUSES.LOADING,
        Error: PLAYER_STATUSES.STOPPED,
        Idle: PLAYER_STATUSES.IDLE
      }[state.status];
      if (status !== undefined && receiver.connectedSenders.length) {
        const changed = status !== lastStatus || state.volume !== lastVolume || Math.abs(state.position - lastPosition) > 3;
        lastStatus = status;
        lastVolume = state.volume;
        lastPosition = state.position;
        if (changed) {
          await player.notifyExternalStateChange(status);
        }
      }
    }
    if (message.type === 'control') {
      if (message.action === 'next') await player.next();
      if (message.action === 'previous') await player.previous();
      if (message.action === 'stop') {
        await receiver.stop();
        send({ type: 'stopped' });
        process.exit(0);
      }
    }
  } catch {
    send({ type: 'error', message: 'Não foi possível executar o comando remoto.' });
  }
}).on('close', () => process.exit(0));

process.on('unhandledRejection', () => send({ type: 'error', message: 'A sessão de controle falhou. Desative e tente novamente.' }));

try {
  await receiver.start();
  const pairing = pairingCodeService();
  pairing.on('response', (code) => send({ type: 'pairing', code }));
  pairing.on('error', () => send({ type: 'error', message: 'Não foi possível obter um código do Google. Tente novamente.' }));
  pairing.start();
  send({ type: 'ready' });
  if (process.env.AUDIAL_RECEIVER_TEST === '1') {
    (async () => {
      const waitFor = async (condition) => {
        const deadline = Date.now() + 40000;
        while (!condition()) {
          if (Date.now() > deadline) throw Error('timeout');
          await new Promise((r) => setTimeout(r, 200));
        }
      };
      try {
        if (!(await player.doPlay({ id: 'HNkfAjBjqdI' }, 0))) throw Error('play');
        await waitFor(() => state.status === 'Playing' && state.position > 3);
        send({ type: 'diagnostic', stage: 'play OK' });
        await player.doPause();
        await waitFor(() => state.status === 'Paused');
        const at = state.position;
        await new Promise((r) => setTimeout(r, 1800));
        if (Math.abs(state.position - at) > 1) throw Error('pause');
        send({ type: 'diagnostic', stage: 'pause OK' });
        await player.doSeek(30);
        await player.doResume();
        await waitFor(() => state.status === 'Playing' && state.position > 32);
        send({ type: 'diagnostic', stage: 'seek and resume OK' });
        await player.doPause();
        send({ type: 'diagnostic', stage: 'PASS' });
      } catch {
        send({ type: 'diagnostic', stage: 'FAIL' });
      }
    })();
  }
} catch {
  send({ type: 'error', message: 'Não foi possível iniciar o receptor do Google.' });
  process.exitCode = 1;
}
