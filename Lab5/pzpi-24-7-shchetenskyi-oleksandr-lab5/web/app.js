// Вебклієнт AquaContour для власника, оператора й адміністратора.
'use strict';

const app = document.getElementById('app');
const MANAGERS = ['Administrator', 'Operator'];
const STAFF = ['Administrator', 'Operator', 'Technician'];
let refreshTimer = null;

const isRole = (list) => list.includes(session.role);

function note(kind, text) {
  return h('div', { class: 'msg ' + kind }, text);
}

/** Виконує дію й показує результат або помилку у контейнері. */
async function guarded(box, action, success) {
  box.replaceChildren();
  try {
    const result = await action();
    if (success) box.append(note('ok', success));
    return result;
  } catch (e) {
    box.append(note('err', e.message));
    return undefined;
  }
}

// ---------- каркас і маршрутизація ----------

const ROUTES = [
  ['#/', 'Об’єкти', renderObjects, null],
  ['#/alerts', 'Сповіщення', renderAlerts, null],
  ['#/tasks', 'Завдання', renderTasks, STAFF.concat(['Owner'])],
  ['#/admin', 'Адміністрування', renderAdmin, ['Administrator']],
];

function shell(content) {
  const hash = location.hash || '#/';
  const nav = ROUTES.filter((r) => !r[3] || r[3].includes(session.role)).map((r) =>
    h('a', { href: r[0], class: hash === r[0] || (r[0] !== '#/' && hash.startsWith(r[0])) ? 'active' : '' }, r[1]));
  app.replaceChildren(
    h('header', { class: 'top' }, h('h1', {}, 'AquaContour'), h('nav', {}, nav),
      h('span', { class: 'who' }, session.role),
      h('button', { class: 'secondary', onclick: logout }, 'Вийти')),
    h('main', {}, content));
}

function logout() {
  session.token = null;
  clearInterval(refreshTimer);
  route();
}
window.addEventListener('aq-logout', route);

async function route() {
  clearInterval(refreshTimer);
  if (!session.token) return renderLogin();
  const hash = location.hash || '#/';
  const object = hash.match(/^#\/object\/([0-9a-f-]{36})$/);
  const content = h('div');
  shell(content);
  if (object) return renderObject(content, object[1]);
  const found = ROUTES.find((r) => r[0] === hash) || ROUTES[0];
  return found[2](content);
}
window.addEventListener('hashchange', route);

// ---------- вхід ----------

function renderLogin() {
  const msg = h('div');
  const email = h('input', { type: 'email', autocomplete: 'username', required: true });
  const password = h('input', { type: 'password', autocomplete: 'current-password', required: true });
  const org = h('input', { placeholder: 'Назва організації' });
  const name = h('input', { placeholder: 'Ім’я' });
  const reg = h('div', { class: 'card', hidden: true }, h('h3', {}, 'Нова організація'),
    h('label', {}, 'Організація', org), h('label', {}, 'Ім’я', name));
  const submit = async (register) => {
    await guarded(msg, async () => {
      const body = { email: email.value, password: password.value };
      if (register) Object.assign(body, { organizationName: org.value, fullName: name.value });
      const token = await api('POST', register ? '/auth/register' : '/auth/login', body);
      session.token = token.accessToken;
      location.hash = '#/';
      route();
    });
  };
  app.replaceChildren(h('div', { class: 'login card' },
    h('h2', {}, 'AquaContour'),
    h('label', {}, 'Електронна пошта', email),
    h('label', {}, 'Пароль', password),
    reg, msg,
    h('div', { class: 'row' },
      h('button', { onclick: () => submit(false) }, 'Увійти'),
      h('button', { class: 'secondary', onclick: () => {
        if (reg.hidden) { reg.hidden = false; return; }
        submit(true);
      } }, 'Зареєструвати організацію'))));
}

// ---------- об'єкти ----------

async function renderObjects(box) {
  box.append(h('h2', {}, 'Об’єкти'));
  const msg = h('div');
  const list = h('div', { class: 'card' });
  box.append(msg, list);
  try {
    const objects = await api('GET', '/objects');
    list.append(objects.length === 0 ? h('p', { class: 'muted' }, 'Об’єктів ще немає.') :
      h('table', {}, h('tr', {}, ['Назва', 'Тип', 'Адреса', 'QR-код'].map((t) => h('th', {}, t))),
        objects.map((o) => h('tr', {},
          h('td', {}, h('a', { href: '#/object/' + o.id }, o.name)),
          h('td', {}, o.type === 'Pool' ? 'Басейн' : 'Фонтан'), h('td', {}, o.address),
          h('td', {}, h('code', {}, o.qrCode))))));
  } catch (e) { msg.append(note('err', e.message)); }

  if (!isRole(MANAGERS)) return;
  const name = h('input', { required: true });
  const type = h('select', {}, h('option', { value: 'Pool' }, 'Басейн'), h('option', { value: 'Fountain' }, 'Фонтан'));
  const address = h('input');
  const zone = h('input', { value: 'Europe/Kyiv' });
  const out = h('div');
  box.append(h('div', { class: 'card' }, h('h3', {}, 'Новий об’єкт'),
    h('div', { class: 'row' }, h('label', { class: 'grow' }, 'Назва', name), h('label', {}, 'Тип', type),
      h('label', { class: 'grow' }, 'Адреса', address), h('label', {}, 'Часовий пояс', zone),
      h('button', { onclick: async () => {
        const created = await guarded(out, () => api('POST', '/objects', {
          name: name.value, type: type.value, address: address.value, timeZone: zone.value, unitSystem: 'Metric' }));
        if (created) location.hash = '#/object/' + created.id;
      } }, 'Створити')), out));
}

// ---------- сторінка об'єкта ----------

async function renderObject(box, id) {
  const msg = h('div');
  box.append(h('p', {}, h('a', { href: '#/' }, '← Усі об’єкти')), msg);
  let object;
  try { object = await api('GET', '/objects/' + id); } catch (e) { box.append(note('err', e.message)); return; }
  box.append(h('h2', {}, object.name), h('p', { class: 'muted' },
    `${object.address} · ${object.timeZone} · QR: `, h('code', {}, object.qrCode)));

  const stats = h('div', { class: 'card' });
  box.append(stats);
  api('GET', `/objects/${id}/statistics`).then((s) => stats.append(
    h('strong', {}, 'Статистика за добу: '),
    `показів ${s.readingCount}, сер. температура ${fmt.num(s.averageTemperatureC)} °C, `,
    `сер. витрата ${fmt.num(s.averageFlowLpm)} л/хв, мін. рівень ${fmt.num(s.minimumWaterLevelCm)} см, `,
    `виконано команд ${s.completedCommands}, закрито завдань ${s.closedTasks}`)).catch(() => {});

  const circuitsBox = h('div');
  box.append(circuitsBox);
  const draw = async () => {
    const circuits = await api('GET', `/objects/${id}/circuits`);
    const cards = await Promise.all(circuits.map(circuitCard));
    circuitsBox.replaceChildren(...cards);
  };
  try { await draw(); } catch (e) { msg.append(note('err', e.message)); }
  refreshTimer = setInterval(() => draw().catch(() => {}), 6000);

  if (isRole(MANAGERS)) {
    const name = h('input'); const level = h('input', { type: 'number', value: 20 });
    const flow = h('input', { type: 'number', value: 10 }); const run = h('input', { type: 'number', value: 240 });
    const out = h('div');
    box.append(h('div', { class: 'card' }, h('h3', {}, 'Новий контур'),
      h('div', { class: 'row' }, h('label', { class: 'grow' }, 'Назва', name),
        h('label', {}, 'Мін. рівень, см', level), h('label', {}, 'Мін. витрата, л/хв', flow),
        h('label', {}, 'Макс. час, хв', run),
        h('button', { onclick: async () => {
          if (await guarded(out, () => api('POST', `/objects/${id}/circuits`, {
            name: name.value, minWaterLevelCm: +level.value, minFlowLpm: +flow.value, maxRunMinutes: +run.value }))) {
            draw();
          }
        } }, 'Додати')), out));
    const text = h('textarea', {}, '');
    const iout = h('div');
    box.append(h('div', { class: 'card' }, h('h3', {}, 'Інструкції власника з обслуговування'),
      h('p', { class: 'muted' }, 'Потрапляють до чернеток звітів. Персональних даних не вносьте.'),
      text, h('button', { onclick: () => guarded(iout, () => api('PUT', `/objects/${id}/instructions`,
        { instructions: text.value }), 'Збережено') }, 'Зберегти'), iout));
  }
}

async function circuitCard(circuit) {
  const [readings, commands, analytics, schedules] = await Promise.all([
    api('GET', `/circuits/${circuit.id}/telemetry`),
    api('GET', `/circuits/${circuit.id}/commands`),
    api('GET', `/circuits/${circuit.id}/analytics`).catch(() => null),
    api('GET', `/circuits/${circuit.id}/schedules`).catch(() => []),
  ]);
  const last = readings[0];
  const age = last ? Math.round((Date.now() - new Date(last.recordedAt)) / 1000) : null;
  const out = h('div');

  const send = (mode) => async () => {
    if (await guarded(out, () => api('POST', `/circuits/${circuit.id}/commands`, { mode }))) {
      const latest = (await api('GET', `/circuits/${circuit.id}/commands`))[0];
      out.replaceChildren(latest.status === 'Rejected'
        ? note('err', `Команду відхилено: ${latest.failureReason}`)
        : note('ok', 'Команду поставлено в чергу; пристрій виконає її під час наступного опитування.'));
    }
  };
  const buttons = isRole(STAFF) ? h('div', { class: 'row' },
    ['Off', 'Circulation', 'Fountain', 'Service', 'EmergencyStop'].map((m) =>
      h('button', { class: m === 'EmergencyStop' ? 'danger' : 'secondary', onclick: send(m) }, MODE_NAMES[m]))) : null;

  const canvases = [['Рівень води, см', 'waterLevelCm'], ['Витрата, л/хв', 'flowLpm'], ['Струм помпи, А', 'pumpCurrentA']]
    .map(([title, key]) => ({ title, key, el: h('canvas', { width: 520, height: 260 }) }));
  const card = h('div', { class: 'card' },
    h('div', { class: 'row' }, h('h3', { class: 'grow' }, circuit.name),
      h('span', { class: 'badge ' + circuit.mode }, MODE_NAMES[circuit.mode] || circuit.mode)),
    h('p', { class: 'muted' }, circuit.controllerSerialNumber
      ? `Контролер ${circuit.controllerSerialNumber}, прошивка ${circuit.controllerFirmwareVersion || 'невідома'}`
      : 'Контролер не прив’язано'),
    last ? h('p', {}, `Останні покази (${age} с тому): рівень ${fmt.num(last.waterLevelCm)} см, `,
      `температура ${fmt.num(last.temperatureC)} °C, витрата ${fmt.num(last.flowLpm)} л/хв, `,
      `струм ${fmt.num(last.pumpCurrentA, 2)} А`) : h('p', { class: 'muted' }, 'Показів ще немає.'),
    h('div', { class: 'charts' }, canvases.map((c) => h('div', {}, h('div', { class: 'muted' }, c.title), c.el))),
    h('p', { class: 'muted' }, 'Вертикальні лінії на графіках – подані команди; видно, як змінилася витрата після них.'),
    buttons, out,
    analytics ? h('p', { class: 'muted' }, `Напрацювання ${fmt.num(analytics.pumpRuntimeHours, 2)} год, відмов ${analytics.failureCount}, `,
      `MTBF ${analytics.mtbfHours === null ? '–' : fmt.num(analytics.mtbfHours, 1) + ' год'}, `,
      `відхилення струму ${fmt.num(analytics.currentDeviationPercent)} %`) : null,
    h('h3', {}, 'Останні команди'),
    h('table', {}, h('tr', {}, ['Час', 'Режим', 'Стан', 'Примітка'].map((t) => h('th', {}, t))),
      commands.slice(0, 5).map((c) => h('tr', {}, h('td', {}, fmt.time(c.createdAt)),
        h('td', {}, MODE_NAMES[c.mode] || c.mode), h('td', {}, h('span', { class: 'badge ' + c.status }, c.status)),
        h('td', {}, c.failureReason || '')))),
    isRole(MANAGERS) ? circuitManagement(circuit, schedules) : null);

  const series = readings.slice().reverse();
  requestAnimationFrame(() => canvases.forEach((c) => drawChart(c.el, series, c.key, commands)));
  return card;
}

function circuitManagement(circuit, schedules) {
  const out = h('div');
  const day = h('select', {}, Object.entries(DAY_NAMES).map(([k, v]) => h('option', { value: k }, v)));
  const time = h('input', { type: 'time', value: '08:00' });
  const minutes = h('input', { type: 'number', value: 60, min: 1, max: 1440 });
  const mode = h('select', {}, ['Circulation', 'Fountain', 'Service'].map((m) => h('option', { value: m }, MODE_NAMES[m])));
  const level = h('input', { type: 'number', value: circuit.minWaterLevelCm });
  const flow = h('input', { type: 'number', value: circuit.minFlowLpm });
  const run = h('input', { type: 'number', value: circuit.maxRunMinutes });
  const serial = h('input', { placeholder: 'Серійний номер' });
  return h('details', {}, h('summary', {}, 'Розклад, граничні значення, контролер'),
    h('h3', {}, 'Розклад'),
    h('table', {}, schedules.map((s) => h('tr', {}, h('td', {}, DAY_NAMES[s.dayOfWeek]), h('td', {}, s.startTime),
      h('td', {}, s.durationMinutes + ' хв'), h('td', {}, MODE_NAMES[s.mode]),
      h('td', {}, h('button', { class: 'secondary', onclick: () => guarded(out, async () => {
        await api('DELETE', `/circuits/${circuit.id}/schedules/${s.id}`);
      }, 'Видалено; оновлення через кілька секунд') }, 'Видалити'))))),
    h('div', { class: 'row' }, h('label', {}, 'День', day), h('label', {}, 'Початок', time),
      h('label', {}, 'Тривалість, хв', minutes), h('label', {}, 'Режим', mode),
      h('button', { onclick: () => guarded(out, () => api('POST', `/circuits/${circuit.id}/schedules`, {
        dayOfWeek: day.value, startTime: time.value.length === 5 ? time.value + ':00' : time.value,
        durationMinutes: +minutes.value, mode: mode.value, isEnabled: true }), 'Запуск додано') }, 'Додати запуск')),
    h('h3', {}, 'Граничні значення'),
    h('div', { class: 'row' }, h('label', {}, 'Мін. рівень, см', level), h('label', {}, 'Мін. витрата, л/хв', flow),
      h('label', {}, 'Макс. час, хв', run),
      h('button', { onclick: () => guarded(out, () => api('PUT', `/circuits/${circuit.id}`, {
        name: circuit.name, minWaterLevelCm: +level.value, minFlowLpm: +flow.value, maxRunMinutes: +run.value }),
        'Збережено; пристрій отримає значення з наступним запитом налаштувань') }, 'Зберегти')),
    isRole(['Administrator']) ? h('div', {},
      h('h3', {}, 'Контролер'),
      h('div', { class: 'row' }, circuit.controllerSerialNumber
        ? [h('button', { class: 'secondary', onclick: () => guarded(out, async () => {
            const result = await api('POST', `/circuits/${circuit.id}/controller/key`, {});
            out.replaceChildren(note('ok', 'Новий ключ (показується один раз): ' + result.deviceKey));
          }) }, 'Замінити ключ пристрою'),
          h('button', { class: 'secondary', onclick: () => guarded(out, () => api('POST', `/circuits/${circuit.id}/calibration`, {}).then(
            (r) => out.replaceChildren(note('ok', `Базовий струм ${r.baselineCurrentA} А за ${r.sampleCount} показами`)))) }, 'Відкалібрувати струм')]
        : [h('label', {}, 'Серійний номер', serial), h('button', { onclick: () => guarded(out, async () => {
            const result = await api('PUT', `/circuits/${circuit.id}/controller`, { serialNumber: serial.value });
            out.replaceChildren(note('ok', 'Ключ пристрою (показується один раз): ' + result.deviceKey));
          }) }, 'Прив’язати контролер')])) : null,
    out);
}

/** Графік показника в часі з вертикальними мітками поданих команд. */
function drawChart(canvas, readings, key, commands) {
  const ctx = canvas.getContext('2d');
  const W = canvas.width, H = canvas.height, pad = { l: 44, r: 8, t: 8, b: 22 };
  ctx.clearRect(0, 0, W, H);
  ctx.font = '16px sans-serif';
  ctx.fillStyle = '#5d6b7a';
  if (readings.length < 2) { ctx.fillText('Недостатньо даних', 14, H / 2); return; }
  const data = readings.slice(-300);
  const t0 = new Date(data[0].recordedAt).getTime(), t1 = new Date(data[data.length - 1].recordedAt).getTime();
  const values = data.map((r) => r[key]);
  let lo = Math.min(...values), hi = Math.max(...values);
  if (hi - lo < 1e-6) { lo -= 1; hi += 1; }
  const x = (t) => pad.l + (t - t0) / Math.max(1, t1 - t0) * (W - pad.l - pad.r);
  const y = (v) => H - pad.b - (v - lo) / (hi - lo) * (H - pad.t - pad.b);

  ctx.strokeStyle = '#d5dde5'; ctx.lineWidth = 1;
  for (let i = 0; i <= 2; i++) {
    const v = lo + (hi - lo) * i / 2;
    ctx.beginPath(); ctx.moveTo(pad.l, y(v)); ctx.lineTo(W - pad.r, y(v)); ctx.stroke();
    ctx.fillText(v.toFixed(1), 2, y(v) + 5);
  }
  ctx.fillText(new Date(t0).toLocaleTimeString('uk-UA', { hour12: false }), pad.l, H - 4);
  const end = new Date(t1).toLocaleTimeString('uk-UA', { hour12: false });
  ctx.fillText(end, W - pad.r - ctx.measureText(end).width, H - 4);

  ctx.strokeStyle = '#b36b00'; ctx.setLineDash([5, 4]);
  commands.forEach((c) => {
    const t = new Date(c.createdAt).getTime();
    if (t < t0 || t > t1) return;
    ctx.beginPath(); ctx.moveTo(x(t), pad.t); ctx.lineTo(x(t), H - pad.b); ctx.stroke();
  });
  ctx.setLineDash([]);
  ctx.strokeStyle = '#0b6aa8'; ctx.lineWidth = 2; ctx.beginPath();
  data.forEach((r, i) => {
    const px = x(new Date(r.recordedAt).getTime()), py = y(r[key]);
    if (i === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
  });
  ctx.stroke();
}

// ---------- сповіщення ----------

async function renderAlerts(box) {
  box.append(h('h2', {}, 'Сповіщення'));
  const msg = h('div'), list = h('div', { class: 'card' });
  const status = h('select', {}, [['', 'Усі'], ['Open', 'Відкриті'], ['Acknowledged', 'Підтверджені'], ['Resolved', 'Закриті']]
    .map(([v, t]) => h('option', { value: v }, t)));
  box.append(h('div', { class: 'row' }, h('label', {}, 'Стан', status),
    h('button', { class: 'secondary', onclick: load }, 'Оновити')), msg, list);
  status.addEventListener('change', load);
  async function load() {
    msg.replaceChildren();
    try {
      const alerts = await api('GET', '/alerts' + (status.value ? '?status=' + status.value : ''));
      list.replaceChildren(alerts.length === 0 ? h('p', { class: 'muted' }, 'Сповіщень немає.') :
        h('table', {}, h('tr', {}, ['Час', 'Вид', 'Рівень', 'Повідомлення', 'Стан', ''].map((t) => h('th', {}, t))),
          alerts.map((a) => h('tr', {}, h('td', {}, fmt.time(a.createdAt)), h('td', {}, a.type),
            h('td', {}, h('span', { class: 'badge ' + a.severity }, a.severity)), h('td', {}, a.message),
            h('td', {}, a.status),
            h('td', {}, isRole(STAFF) ? [
              a.status === 'Open' ? h('button', { class: 'secondary', onclick: () => act(a, 'acknowledge') }, 'Підтвердити') : null,
              a.status !== 'Resolved' ? h('button', { class: 'secondary', onclick: () => act(a, 'resolve') }, 'Закрити') : null,
              isRole(MANAGERS) && !a.serviceTaskId ? h('button', { class: 'secondary', onclick: () => act(a, 'service-task') }, 'Завдання') : null,
              h('button', { class: 'secondary', onclick: () => explain(a) }, 'Пояснення')] : null)))));
    } catch (e) { msg.append(note('err', e.message)); }
  }
  async function act(alert, action) {
    await guarded(msg, () => api('POST', `/alerts/${alert.id}/${action}`, {}));
    load();
  }
  async function explain(alert) {
    const draft = await guarded(msg, () => api('POST', `/alerts/${alert.id}/explanation`, {}));
    if (draft) msg.append(h('div', { class: 'card' }, h('strong', {}, `Пояснення (${draft.generator}), потребує перегляду людиною:`),
      h('pre', {}, draft.text)));
  }
  load();
}

// ---------- сервісні завдання ----------

async function renderTasks(box) {
  box.append(h('h2', {}, 'Сервісні завдання'));
  const msg = h('div'), list = h('div', { class: 'card' }), detail = h('div');
  box.append(msg, list, detail);
  const [objects, users] = await Promise.all([api('GET', '/objects'),
    isRole(MANAGERS) ? api('GET', '/users').catch(() => []) : []]);
  const names = Object.fromEntries(objects.map((o) => [o.id, o.name]));
  async function load() {
    try {
      const tasks = await api('GET', '/service-tasks');
      list.replaceChildren(tasks.length === 0 ? h('p', { class: 'muted' }, 'Завдань немає.') :
        h('table', {}, h('tr', {}, ['Завдання', 'Об’єкт', 'Строк', 'Стан', ''].map((t) => h('th', {}, t))),
          tasks.map((t) => h('tr', {}, h('td', {}, t.title), h('td', {}, names[t.waterObjectId] || ''),
            h('td', {}, t.dueDate), h('td', {}, h('span', { class: 'badge ' + t.status }, t.status)),
            h('td', {}, h('button', { class: 'secondary', onclick: () => open(t) }, 'Акт і звіт'))))));
    } catch (e) { msg.append(note('err', e.message)); }
  }
  async function open(task) {
    const out = h('div');
    detail.replaceChildren(h('div', { class: 'card' }, h('h3', {}, task.title), out));
    try {
      const report = await api('GET', `/service-tasks/${task.id}/report`);
      out.append(h('p', {}, `Акт від ${fmt.time(report.performedAt)}: ${report.notes || ''}`),
        h('ul', {}, (report.checklist || []).map((c) => h('li', {}, (c.isDone ? '✔ ' : '✘ ') + c.item))),
        h('ul', {}, (report.measurements || []).map((m) => h('li', {}, `${m.parameter}: ${m.value} ${m.unit || ''}`))));
    } catch (e) { out.append(h('p', { class: 'muted' }, 'Акта ще немає.')); }
    if (isRole(MANAGERS)) {
      out.append(h('button', { onclick: async () => {
        const draft = await guarded(out, () => api('POST', `/service-tasks/${task.id}/drafts`, {}));
        if (draft) { out.append(draftEditor(draft)); }
      } }, 'Створити чернетку звіту'));
    }
  }
  function draftEditor(draft) {
    const text = h('textarea', {}, draft.text); text.value = draft.text;
    const out = h('div');
    return h('div', { class: 'card' }, h('strong', {}, `Чернетка (${draft.generator}): набуває чинності лише після затвердження`),
      text, h('div', { class: 'row' },
        h('button', { onclick: () => guarded(out, () => api('POST', `/drafts/${draft.id}/review`, { approve: true, text: text.value }), 'Затверджено') }, 'Затвердити'),
        h('button', { class: 'danger', onclick: () => guarded(out, () => api('POST', `/drafts/${draft.id}/review`, { approve: false }), 'Відхилено') }, 'Відхилити')), out);
  }
  if (isRole(MANAGERS)) {
    const object = h('select', {}, objects.map((o) => h('option', { value: o.id }, o.name)));
    const title = h('input'); const due = h('input', { type: 'date', value: new Date(Date.now() + 864e5).toISOString().slice(0, 10) });
    const assignee = h('select', {}, h('option', { value: '' }, 'Не призначено'),
      users.filter((u) => u.role === 'Technician').map((u) => h('option', { value: u.id }, u.fullName)));
    const out = h('div');
    box.append(h('div', { class: 'card' }, h('h3', {}, 'Нове завдання'), h('div', { class: 'row' },
      h('label', {}, 'Об’єкт', object), h('label', { class: 'grow' }, 'Назва', title), h('label', {}, 'Строк', due),
      h('label', {}, 'Виконавець', assignee),
      h('button', { onclick: async () => { if (await guarded(out, () => api('POST', '/service-tasks', {
        waterObjectId: object.value, title: title.value, dueDate: due.value, assigneeId: assignee.value || null, status: 'Planned' }))) load(); } }, 'Створити')), out));
  }
  load();
}

// ---------- адміністрування ----------

async function renderAdmin(box) {
  box.append(h('h2', {}, 'Адміністрування'));
  const tabs = [['Користувачі', adminUsers], ['Налаштування', adminSettings], ['Журнал дій', adminAudit],
    ['Дані', adminData], ['Прошивки', adminFirmware], ['Сертифікати', adminCertificates], ['Стан системи', adminSystem]];
  const body = h('div'); const bar = h('div', { class: 'tabs' });
  tabs.forEach(([title, fn], i) => bar.append(h('button', { class: i === 0 ? 'active' : '', onclick: (ev) => {
    [...bar.children].forEach((b) => b.classList.remove('active')); ev.target.classList.add('active');
    body.replaceChildren(); fn(body);
  } }, title)));
  box.append(bar, body);
  adminUsers(body);
}

async function adminUsers(box) {
  const msg = h('div'), list = h('div', { class: 'card' });
  box.append(msg, list);
  async function load() {
    const users = await api('GET', '/users');
    list.replaceChildren(h('table', {}, h('tr', {}, ['Користувач', 'Пошта', 'Роль', 'Стан', ''].map((t) => h('th', {}, t))),
      users.map((u) => h('tr', {}, h('td', {}, u.fullName), h('td', {}, u.email), h('td', {}, u.role),
        h('td', {}, u.isBlocked ? h('span', { class: 'badge Rejected' }, 'заблоковано') : h('span', { class: 'badge Valid' }, 'активний')),
        h('td', {}, [
          h('button', { class: 'secondary', onclick: async () => { await guarded(msg, () => api('POST', `/admin/users/${u.id}/${u.isBlocked ? 'unblock' : 'block'}`, {})); load(); } },
            u.isBlocked ? 'Розблокувати' : 'Заблокувати'),
          h('button', { class: 'secondary', onclick: () => { const p = prompt('Новий пароль (від 10 символів)'); if (p) guarded(msg, () => api('PUT', `/admin/users/${u.id}/password`, { password: p }), 'Пароль змінено'); } }, 'Пароль')])))));
  }
  const email = h('input', { type: 'email' }), name = h('input'), pass = h('input', { type: 'password' });
  const role = h('select', {}, ['Operator', 'Technician', 'Owner', 'Administrator'].map((r) => h('option', { value: r }, r)));
  box.append(h('div', { class: 'card' }, h('h3', {}, 'Новий користувач'), h('div', { class: 'row' },
    h('label', {}, 'Пошта', email), h('label', {}, 'Ім’я', name), h('label', {}, 'Пароль', pass), h('label', {}, 'Роль', role),
    h('button', { onclick: async () => { if (await guarded(msg, () => api('POST', '/users', { email: email.value, fullName: name.value,
      password: pass.value, role: role.value, language: 'uk' }), 'Користувача створено')) load(); } }, 'Створити'))));
  load().catch((e) => msg.append(note('err', e.message)));
}

async function adminSettings(box) {
  const msg = h('div'); box.append(msg);
  const s = await api('GET', '/admin/settings');
  const fields = [['levelHysteresisCm', 'Запас рівня Δ, см'], ['filterWindow', 'Вікно фільтра'], ['dryRunSeconds', 'Сухий хід, с'],
    ['currentDeviationPercent', 'Відхилення струму, %'], ['offlineAfterMinutes', 'Немає зв’язку, хв'],
    ['commandTtlSeconds', 'Строк команди, с'], ['telemetryRetentionDays', 'Зберігання даних, діб']];
  const inputs = Object.fromEntries(fields.map(([k]) => [k, h('input', { type: 'number', step: 'any', value: s[k] })]));
  const llm = h('input', { type: 'checkbox', checked: s.languageModelEnabled });
  box.append(h('div', { class: 'card' }, h('div', { class: 'row' }, fields.map(([k, t]) => h('label', {}, t, inputs[k])),
    h('label', {}, 'Мовна модель', llm),
    h('button', { onclick: () => guarded(msg, () => api('PUT', '/admin/settings',
      Object.assign(Object.fromEntries(fields.map(([k]) => [k, +inputs[k].value])), { languageModelEnabled: llm.checked })), 'Збережено') }, 'Зберегти'))));
}

async function adminAudit(box) {
  const msg = h('div'), list = h('div', { class: 'card' });
  const entity = h('input', { placeholder: 'Сутність, напр. Alert' });
  let page = 1;
  async function load() {
    msg.replaceChildren();
    try {
      const data = await api('GET', `/admin/audit-log?page=${page}&pageSize=15` + (entity.value ? '&entity=' + encodeURIComponent(entity.value) : ''));
      list.replaceChildren(h('p', { class: 'muted' }, `Записів: ${data.total}, сторінка ${data.page}`),
        h('table', {}, h('tr', {}, ['Час', 'Дія', 'Сутність', 'Користувач'].map((t) => h('th', {}, t))),
          data.items.map((i) => h('tr', {}, h('td', {}, fmt.time(i.createdAt)), h('td', {}, i.action), h('td', {}, i.entityName),
            h('td', {}, h('code', {}, String(i.userId).slice(0, 8)))))),
        h('div', { class: 'row' }, h('button', { class: 'secondary', disabled: page <= 1, onclick: () => { page--; load(); } }, '←'),
          h('button', { class: 'secondary', disabled: page * 15 >= data.total, onclick: () => { page++; load(); } }, '→')));
    } catch (e) { msg.append(note('err', e.message)); }
  }
  box.append(h('div', { class: 'row' }, h('label', {}, 'Фільтр', entity), h('button', { onclick: () => { page = 1; load(); } }, 'Застосувати')), msg, list);
  load();
}

async function adminData(box) {
  const msg = h('div'); const file = h('input', { type: 'file', accept: 'application/json' });
  box.append(h('div', { class: 'card' }, h('h3', {}, 'Експорт і імпорт'),
    h('p', { class: 'muted' }, 'Експорт містить налаштування, об’єкти, контури та розклади без користувачів і ключів пристроїв.'),
    h('div', { class: 'row' }, h('button', { onclick: async () => {
      const data = await guarded(msg, () => api('GET', '/admin/export'));
      if (!data) return;
      const a = h('a', { href: URL.createObjectURL(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' })), download: 'aquacontour-export.json' });
      a.click();
    } }, 'Експортувати'), h('label', {}, 'Файл імпорту', file),
    h('button', { class: 'secondary', onclick: () => guarded(msg, async () => {
      const doc = JSON.parse(await file.files[0].text());
      const r = await api('POST', '/admin/import', doc);
      msg.replaceChildren(note('ok', 'Імпорт виконано: ' + JSON.stringify(r)));
    }) }, 'Імпортувати')), msg));
}

async function adminFirmware(box) {
  const msg = h('div'), list = h('div', { class: 'card' });
  const version = h('input', { placeholder: '1.1.0' }), file = h('input', { type: 'file' });
  async function load() {
    const items = await api('GET', '/firmware');
    list.replaceChildren(items.length === 0 ? h('p', { class: 'muted' }, 'Випусків немає.') :
      h('table', {}, h('tr', {}, ['Версія', 'Розмір', 'SHA-256', 'Стан', ''].map((t) => h('th', {}, t))),
        items.map((f) => h('tr', {}, h('td', {}, f.version), h('td', {}, f.sizeBytes + ' Б'), h('td', {}, h('code', {}, f.sha256.slice(0, 16) + '…')),
          h('td', {}, f.isActive ? 'активний' : 'відкликано'),
          h('td', {}, h('button', { class: 'secondary', onclick: async () => { await guarded(msg, () => api('POST', `/firmware/${f.id}/${f.isActive ? 'withdraw' : 'activate'}`, {})); load(); } },
            f.isActive ? 'Відкликати' : 'Повернути'))))));
  }
  box.append(h('div', { class: 'card' }, h('h3', {}, 'Новий випуск прошивки'), h('div', { class: 'row' },
    h('label', {}, 'Версія', version), h('label', {}, 'Образ', file),
    h('button', { onclick: async () => {
      if (!file.files[0]) { msg.replaceChildren(note('err', 'Оберіть файл образу')); return; }
      const bytes = new Uint8Array(await file.files[0].arrayBuffer());
      let binary = ''; for (let i = 0; i < bytes.length; i += 8192) binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
      if (await guarded(msg, () => api('POST', '/firmware', { version: version.value, imageBase64: btoa(binary) }), 'Випуск завантажено')) load();
    } }, 'Завантажити'))), msg, list);
  load().catch((e) => msg.append(note('err', e.message)));
}

async function adminCertificates(box) {
  const msg = h('div'), list = h('div', { class: 'card' });
  const name = h('input'), pem = h('textarea', { placeholder: '-----BEGIN CERTIFICATE-----' });
  async function load() {
    const items = await api('GET', '/certificates');
    list.replaceChildren(items.length === 0 ? h('p', { class: 'muted' }, 'Сертифікатів немає.') :
      h('table', {}, h('tr', {}, ['Назва', 'Суб’єкт', 'Діє до', 'Стан', ''].map((t) => h('th', {}, t))),
        items.map((c) => h('tr', {}, h('td', {}, c.name), h('td', {}, c.subject), h('td', {}, fmt.time(c.notAfter)),
          h('td', {}, h('span', { class: 'badge ' + c.status }, c.status)),
          h('td', {}, c.status !== 'Revoked' ? h('button', { class: 'secondary', onclick: async () => { await guarded(msg, () => api('POST', `/certificates/${c.id}/revoke`, {})); load(); } }, 'Відкликати') : null)))));
  }
  box.append(h('div', { class: 'card' }, h('h3', {}, 'Реєстрація сертифіката'), h('p', { class: 'muted' }, 'Лише відкритий сертифікат; приватний ключ сервер відхиляє.'),
    h('label', {}, 'Назва', name), h('label', {}, 'PEM', pem),
    h('button', { onclick: async () => { if (await guarded(msg, () => api('POST', '/certificates', { name: name.value, pem: pem.value }), 'Зареєстровано')) load(); } }, 'Зареєструвати')), msg, list);
  load().catch((e) => msg.append(note('err', e.message)));
}

async function adminSystem(box) {
  const msg = h('div'), out = h('pre', {});
  const key = h('input', { type: 'password', placeholder: 'X-System-Key' });
  box.append(h('div', { class: 'card' }, h('p', { class: 'muted' }, 'Стан платформи доступний лише її оператору за окремим ключем; ключ не зберігається.'),
    h('div', { class: 'row' }, h('label', { class: 'grow' }, 'Ключ оператора платформи', key),
      h('button', { onclick: async () => {
        msg.replaceChildren();
        try {
          const r = await fetch(API + '/system/status', { headers: { 'X-System-Key': key.value } });
          if (!r.ok) throw new Error('Ключ не прийнято (' + r.status + ')');
          out.textContent = JSON.stringify(await r.json(), null, 2);
        } catch (e) { msg.append(note('err', e.message)); }
      } }, 'Показати стан')), msg, out));
}

route();
