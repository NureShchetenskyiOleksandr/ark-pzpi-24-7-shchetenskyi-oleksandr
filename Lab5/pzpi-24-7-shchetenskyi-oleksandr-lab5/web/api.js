// Спільний шар доступу до API для вебклієнта та мобільного клієнта.
'use strict';

const API = '/api/v1';

const session = {
  get token() { return localStorage.getItem('aq_token'); },
  set token(value) {
    if (value) localStorage.setItem('aq_token', value);
    else localStorage.removeItem('aq_token');
  },
  /** Дані з токена (без перевірки підпису: перевіряє сервер). */
  get claims() {
    try {
      const payload = this.token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
      return JSON.parse(decodeURIComponent(escape(atob(payload))));
    } catch (e) {
      return null;
    }
  },
  get role() { return (this.claims && this.claims.role) || ''; },
};

class ApiError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

/** Мережева помилка (сервер недоступний) відрізняється від відповіді сервера. */
class NetworkError extends Error {}

async function api(method, path, body) {
  const headers = {};
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (session.token) headers['Authorization'] = 'Bearer ' + session.token;
  let response;
  try {
    response = await fetch(API + path, {
      method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch (e) {
    throw new NetworkError('Сервер недоступний');
  }
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch (e) { data = null; }
  if (!response.ok) {
    if (response.status === 401 && session.token) {
      session.token = null;
      window.dispatchEvent(new Event('aq-logout'));
    }
    const detail = data && (data.title || data.detail || data.message);
    throw new ApiError(response.status, detail || ('Помилка ' + response.status));
  }
  return data;
}

function uuid() {
  if (crypto.randomUUID) return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

/** Побудова DOM без innerHTML: дані з сервера потрапляють лише у textContent. */
function h(tag, attrs, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(attrs || {})) {
    if (value === null || value === undefined || value === false) continue;
    if (key.startsWith('on')) el.addEventListener(key.slice(2), value);
    else if (key === 'class') el.className = value;
    else if (key === 'value') el.value = value;
    else if (key === 'checked' || key === 'disabled' || key === 'selected') el[key] = !!value;
    else el.setAttribute(key, value === true ? '' : value);
  }
  for (const child of children.flat()) {
    if (child === null || child === undefined || child === false) continue;
    el.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return el;
}

const fmt = {
  time(iso) {
    if (!iso) return '–';
    return new Date(iso).toLocaleString('uk-UA', { hour12: false });
  },
  num(value, digits = 1) {
    return value === null || value === undefined ? '–' : Number(value).toFixed(digits);
  },
};

const MODE_NAMES = {
  Off: 'Вимкнено', Circulation: 'Циркуляція', Fountain: 'Фонтанна програма',
  Service: 'Сервіс', EmergencyStop: 'Аварійна зупинка',
};
const DAY_NAMES = {
  Monday: 'Понеділок', Tuesday: 'Вівторок', Wednesday: 'Середа', Thursday: 'Четвер',
  Friday: 'П’ятниця', Saturday: 'Субота', Sunday: 'Неділя',
};
