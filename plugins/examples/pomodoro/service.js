// «Pomodoro», plugin de ejemplo de MyMouse con un servicio en Node.js (plugins/README.md §4). Necesita Node 22 o más nueva y
// nada más: usa el WebSocket que trae Node, sin paquetes de npm.
//
// MyMouse lo arranca al activar el plugin con `node service.js --port <puerto> --token <token>` y él se conecta a la API por
// WebSocket (JSON-RPC 2.0, un mensaje por trama; api/README.md §12). Pone una tarjeta en la caja de herramientas con un botón para
// empezar o parar 25 minutos de trabajo, la actualiza cada minuto y avisa al terminar. La acción «empezar» (de una forma, un botón
// del panel o `mymouse action run plugin:pomodoro/empezar`) hace lo mismo que el botón.
//
// Los minutos se pueden cambiar en config.json, en la carpeta de configuración del plugin (MYMOUSE_PLUGIN_CONFIG_DIR):
//   { "minutes": 50 }

const fs = require('node:fs');
const path = require('node:path');

const arg = (name) => {
  const i = process.argv.indexOf(name);
  return i >= 0 ? process.argv[i + 1] : undefined;
};
const port = arg('--port') ?? process.env.MYMOUSE_PORT;
const token = arg('--token') ?? process.env.MYMOUSE_TOKEN;
if (!port || !token) {
  console.error('Pomodoro es un plugin de MyMouse: lo arranca MyMouse con --port y --token.');
  process.exit(2);
}

const minutes = readMinutes();
let lang = process.env.MYMOUSE_LANG ?? 'es';
let endsAt = null; // cuándo termina el pomodoro en marcha (ms), o null
let timer = null;
let shown = null; // el texto que tiene la tarjeta, para no mandarlo otra vez si no cambia

const texts = {
  es: {
    ready: (m) => `Pomodoro de ${m} min`,
    left: (m) => `Pomodoro: quedan ${m} min`,
    start: 'Empezar',
    stop: 'Parar',
    done: (m) => `${m} min de trabajo. ¡A descansar!`,
  },
  en: {
    ready: (m) => `${m}-minute pomodoro`,
    left: (m) => `Pomodoro: ${m} min left`,
    start: 'Start',
    stop: 'Stop',
    done: (m) => `${m} minutes of work. Take a break!`,
  },
};
const t = () => (lang.startsWith('es') ? texts.es : texts.en);

// --- JSON-RPC sobre el WebSocket ---------------------------------------------------------------------------------------------

const socket = new WebSocket(`ws://127.0.0.1:${port}/`);
let nextId = 0;
const pending = new Map();

// Una petición: MyMouse contesta con el mismo id, con result o con error ({code, message, data: {code}}).
function call(method, params) {
  const id = ++nextId;
  socket.send(JSON.stringify({ jsonrpc: '2.0', id, method, params }));
  return new Promise((resolve, reject) => pending.set(id, { resolve, reject }));
}

// Lo que sale mal se escribe en la salida de errores: MyMouse lo guarda en el registro del plugin (Plugins… → Log).
const report = (promise) => promise.catch((e) => console.error(e.message));

socket.addEventListener('open', async () => {
  try {
    // El primer mensaje: initialize con el token. Los permisos que se reciben son los del plugin.json.
    await call('initialize', {
      api: 1,
      client: { name: 'pomodoro', version: '1.0.0' },
      permissions: ['notify', 'toolbox'],
      token,
    });
    socket.send(JSON.stringify({ jsonrpc: '2.0', method: 'initialized' }));
    showCard();
  } catch (e) {
    console.error(`MyMouse no aceptó la conexión: ${e.message}`);
    process.exit(1);
  }
});

socket.addEventListener('message', (event) => {
  const message = JSON.parse(event.data);
  // Una respuesta a una de nuestras peticiones.
  if (message.id !== undefined && pending.has(message.id)) {
    const { resolve, reject } = pending.get(message.id);
    pending.delete(message.id);
    if (message.error) reject(new Error(`${message.error.message} (${message.error.data?.code ?? message.error.code})`));
    else resolve(message.result);
    return;
  }
  // Una notificación de MyMouse. Las que no se conocen se ignoran: las traerá una versión más nueva.
  switch (message.method) {
    case 'plugin.action': // la acción «empezar» o el botón de la tarjeta (los dos tienen el id «empezar»)
      if (message.params.id === 'empezar') toggle();
      break;
    case 'lang.changed':
      lang = message.params.lang;
      showCard(true);
      break;
    case 'plugin.stop': // MyMouse lo va a parar: tiene 3 s para salir
      socket.close();
      break;
  }
});

// MyMouse se cerró o nos paró: se sale con 0, que no cuenta como caída.
socket.addEventListener('close', () => process.exit(0));
socket.addEventListener('error', () => process.exit(1));

// --- El pomodoro ---------------------------------------------------------------------------------------------------------------

function toggle() {
  if (endsAt === null) {
    endsAt = Date.now() + minutes * 60_000;
    timer = setInterval(tick, 1000);
  } else {
    stop();
  }
  showCard();
}

function stop() {
  endsAt = null;
  clearInterval(timer);
  timer = null;
}

function tick() {
  if (Date.now() < endsAt) {
    showCard();
    return;
  }
  stop();
  report(call('notify.show', { title: 'Pomodoro', text: t().done(minutes) }));
  showCard();
}

// La tarjeta solo se manda cuando cambia su texto: como mucho una vez por minuto.
function showCard(force = false) {
  const running = endsAt !== null;
  const text = running ? t().left(Math.ceil((endsAt - Date.now()) / 60_000)) : t().ready(minutes);
  if (text === shown && !force) return;
  shown = text;
  report(call('toolbox.setCard', {
    text,
    buttons: [{ id: 'empezar', text: running ? t().stop : t().start }],
  }));
}

function readMinutes() {
  const dir = process.env.MYMOUSE_PLUGIN_CONFIG_DIR;
  try {
    const config = JSON.parse(fs.readFileSync(path.join(dir, 'config.json'), 'utf8'));
    if (typeof config.minutes === 'number' && config.minutes > 0 && config.minutes <= 180) return config.minutes;
  } catch {
    // Sin config.json (o si no vale): los 25 minutos de siempre.
  }
  return 25;
}
