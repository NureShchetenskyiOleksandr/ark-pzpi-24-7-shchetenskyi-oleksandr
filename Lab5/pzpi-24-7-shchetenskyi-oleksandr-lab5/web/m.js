// Мобільний клієнт техніка (PWA): QR-код, чек-лист обходу, акт робіт без мережі.
'use strict';

const app = document.getElementById('app');
const QUEUE_KEY = 'aq_queue';
const CACHE_KEY = 'aq_cache';
const DEFAULT_CHECKLIST = ['Огляд забірного отвору', 'Очищення фільтра', 'Перевірка кнопки зупинки', 'Перевірка рівня води'];

const queue = {
  get items() { try { return JSON.parse(localStorage.getItem(QUEUE_KEY)) || []; } catch (e) { return []; } },
  set items(list) { localStorage.setItem(QUEUE_KEY, JSON.stringify(list)); },
};
const cache = {
  get data() { try { return JSON.parse(localStorage.getItem(CACHE_KEY)) || { objects: [], tasks: [] }; } catch (e) { return { objects: [], tasks: [] }; } },
  set data(value) { localStorage.setItem(CACHE_KEY, JSON.stringify(value)); },
};

if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => {});

const note = (kind, text) => h('div', { class: 'msg ' + kind }, text);
// Зміна стану мережі оновлює лише індикатор: форма акта, яку заповнює технік, не перебудовується.
let statusBadge = null;
let queueLabel = null;
function updateStatus() {
  if (!statusBadge) return;
  statusBadge.className = 'badge ' + (navigator.onLine ? 'Valid' : 'Rejected');
  statusBadge.textContent = navigator.onLine ? 'є мережа' : 'без мережі';
  queueLabel.textContent = `Актів у черзі синхронізації: ${queue.items.filter((x) => !x.error).length}`;
}
window.addEventListener('online', () => { updateStatus(); sync().then(updateStatus); });
window.addEventListener('offline', updateStatus);
window.addEventListener('aq-logout', render);

/** Завантажує довідники для роботи без мережі. */
async function refresh() {
  try {
    const [objects, tasks] = await Promise.all([api('GET', '/objects'), api('GET', '/service-tasks')]);
    cache.data = { objects, tasks };
  } catch (e) { /* лишаються попередні дані */ }
}

/** Надсилає акти з черги; повтор безпечний, бо сервер розпізнає clientRequestId.
 *  Акт, який сервер відхилив, не видаляється: технік бачить причину й вирішує, що робити. */
async function sync() {
  if (!session.token) return { sent: 0, left: queue.items.length };
  let sent = 0;
  for (const item of queue.items.filter((x) => !x.error)) {
    try {
      await api('POST', `/service-tasks/${item.taskId}/report`, item.body);
      queue.items = queue.items.filter((x) => x.body.clientRequestId !== item.body.clientRequestId);
      sent++;
    } catch (e) {
      if (e instanceof NetworkError) break;
      queue.items = queue.items.map((x) => (x.body.clientRequestId === item.body.clientRequestId
        ? Object.assign({}, x, { error: e.message }) : x));
    }
  }
  return { sent, left: queue.items.length };
}

let state = { object: null, task: null, message: null };

function render() {
  if (!session.token) return renderLogin();
  const online = navigator.onLine;
  const pending = queue.items.filter((x) => !x.error).length;
  const data = cache.data;
  const qr = h('input', { placeholder: 'Значення QR-коду', autocomplete: 'off' });
  const video = h('video', { playsinline: true, hidden: true, width: 280 });
  const out = h('div');

  const find = (value) => {
    const object = data.objects.find((o) => o.qrCode === value.trim());
    if (!object) { out.replaceChildren(note('err', 'Об’єкт із таким QR-кодом не знайдено')); return; }
    state = { object, task: null, message: null };
    render();
  };

  const scan = async () => {
    if (!('BarcodeDetector' in window)) { out.replaceChildren(note('err', 'Сканування не підтримується цим браузером: введіть значення вручну')); return; }
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } });
      video.srcObject = stream; video.hidden = false; await video.play();
      const detector = new BarcodeDetector({ formats: ['qr_code'] });
      const tick = async () => {
        const codes = await detector.detect(video);
        if (codes.length) { stream.getTracks().forEach((t) => t.stop()); find(codes[0].rawValue); return; }
        if (!video.hidden) requestAnimationFrame(tick);
      };
      tick();
    } catch (e) { out.replaceChildren(note('err', 'Немає доступу до камери')); }
  };

  const head = h('div', {},
    h('header', { class: 'top' }, h('h1', {}, 'AquaContour'), h('span', { class: 'who grow' }, session.role),
      h('button', { class: 'secondary', onclick: () => { session.token = null; render(); } }, 'Вийти')),
    h('main', {},
      h('div', { class: 'card' }, statusBadge = h('span', { class: 'badge ' + (online ? 'Valid' : 'Rejected') }, online ? 'є мережа' : 'без мережі'),
        ' ', queueLabel = h('span', { class: 'muted' }, `Актів у черзі синхронізації: ${pending}`), ' ',
        h('button', { class: 'secondary', disabled: !online, onclick: async () => {
          const r = await sync(); await refresh();
          state.message = note(r.left ? 'err' : 'ok', `Надіслано ${r.sent}, залишилось ${r.left}`); render();
        } }, 'Синхронізувати')),
      state.message,
      queue.items.filter((x) => x.error).map((x) => h('div', { class: 'msg err' },
        `Сервер відхилив акт: ${x.error}. `,
        h('button', { class: 'secondary', onclick: () => { queue.items = queue.items.filter((y) => y !== x && y.body.clientRequestId !== x.body.clientRequestId); render(); } }, 'Відхилити акт'))),
      state.object ? taskView(data) : h('div', { class: 'card' }, h('h3', {}, 'Ідентифікація об’єкта'),
        h('div', { class: 'row' }, h('label', { class: 'grow' }, 'QR-код', qr),
          h('button', { onclick: () => find(qr.value) }, 'Знайти'), h('button', { class: 'secondary', onclick: scan }, 'Сканувати')),
        video, out,
        h('p', { class: 'muted' }, 'Об’єкти: ' + (data.objects.map((o) => `${o.name} (${o.qrCode})`).join('; ') || 'дані ще не завантажено')))));
  app.replaceChildren(head);
}

function taskView(data) {
  const object = state.object;
  const tasks = data.tasks.filter((t) => t.waterObjectId === object.id && t.status !== 'Closed');
  const wrap = h('div', {}, h('p', {}, h('button', { class: 'secondary', onclick: () => { state = { object: null, task: null, message: null }; render(); } }, '← Інший об’єкт')),
    h('h2', {}, object.name), h('p', { class: 'muted' }, object.address));
  if (tasks.length === 0) return wrap.append(h('div', { class: 'card' }, 'Для цього об’єкта немає відкритих завдань.')) || wrap;
  const task = state.task ? tasks.find((t) => t.id === state.task) : null;
  if (!task) {
    wrap.append(h('div', { class: 'card' }, h('h3', {}, 'Завдання'), tasks.map((t) =>
      h('p', {}, h('button', { onclick: () => { state.task = t.id; render(); } }, t.title), ' ', h('span', { class: 'muted' }, 'до ' + t.dueDate)))));
    return wrap;
  }

  const checks = DEFAULT_CHECKLIST.map((item) => ({ item, box: h('input', { type: 'checkbox' }) }));
  const notes = h('textarea', { placeholder: 'Примітки' });
  const rows = h('div');
  const addRow = () => {
    const row = { p: h('input', { placeholder: 'Параметр' }), v: h('input', { type: 'number', step: 'any', placeholder: 'Значення' }), u: h('input', { placeholder: 'Од.' }) };
    rows.append(h('div', { class: 'row' }, h('label', { class: 'grow' }, row.p), h('label', {}, row.v), h('label', {}, row.u)));
    measurements.push(row);
  };
  const measurements = [];
  addRow();
  const out = h('div');
  wrap.append(h('div', { class: 'card' }, h('h3', {}, task.title), h('h3', {}, 'Чек-лист обходу'),
    checks.map((c) => h('label', { class: 'row' }, c.box, c.item)),
    h('h3', {}, 'Ручні вимірювання'), rows, h('button', { class: 'secondary', onclick: addRow }, '+ вимірювання'),
    h('h3', {}, 'Примітки'), notes,
    h('p', {}, h('button', { onclick: async () => {
      const body = {
        clientRequestId: uuid(), notes: notes.value, performedAt: new Date().toISOString(),
        checklist: checks.map((c) => ({ item: c.item, isDone: c.box.checked })),
        measurements: measurements.filter((m) => m.p.value && m.v.value !== '').map((m) => ({ parameter: m.p.value, value: +m.v.value, unit: m.u.value })),
      };
      if (body.measurements.some((m) => !m.unit.trim())) { out.replaceChildren(note('err', 'Вкажіть одиницю виміру для кожного вимірювання')); return; }
      try {
        if (!navigator.onLine) throw new NetworkError('offline');
        await api('POST', `/service-tasks/${task.id}/report`, body);
        state = { object: null, task: null, message: note('ok', 'Акт надіслано на сервер') };
      } catch (e) {
        if (!(e instanceof NetworkError)) { out.replaceChildren(note('err', e.message)); return; }
        queue.items = queue.items.concat([{ taskId: task.id, body }]);
        state = { object: null, task: null, message: note('ok', 'Мережі немає: акт збережено на пристрої й буде надіслано пізніше') };
      }
      render();
    } }, 'Сформувати акт')), out));
  return wrap;
}

function renderLogin() {
  const email = h('input', { type: 'email', autocomplete: 'username' });
  const password = h('input', { type: 'password', autocomplete: 'current-password' });
  const msg = h('div');
  app.replaceChildren(h('div', { class: 'login card' }, h('h2', {}, 'AquaContour: технік'),
    h('label', {}, 'Електронна пошта', email), h('label', {}, 'Пароль', password), msg,
    h('button', { onclick: async () => {
      msg.replaceChildren();
      try {
        const token = await api('POST', '/auth/login', { email: email.value, password: password.value });
        session.token = token.accessToken; await refresh(); await sync(); render();
      } catch (e) { msg.append(note('err', e.message)); }
    } }, 'Увійти')));
}

refresh().then(render);
render();
