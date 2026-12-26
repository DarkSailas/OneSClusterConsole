'use strict';

/* =========================================================================
   1С: Cluster Console — клиентская часть
   ========================================================================= */

// ---------- Утилиты ----------

const $ = (selector, root = document) => root.querySelector(selector);

/** Создаёт элемент: el('div', {class: 'x', onclick}, 'text', childNode). Текст всегда через textContent. */
function el(tag, attrs = {}, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(attrs || {})) {
    if (value === undefined || value === null || value === false) continue;
    if (key === 'class') node.className = value;
    else if (key === 'dataset') Object.assign(node.dataset, value);
    else if (key.startsWith('on') && typeof value === 'function') node.addEventListener(key.slice(2), value);
    else if (key === 'value') node.value = value;
    else if (key === 'checked') node.checked = !!value;
    else node.setAttribute(key, value === true ? '' : String(value));
  }
  for (const child of children.flat()) {
    if (child === null || child === undefined || child === false) continue;
    node.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return node;
}

const MATERIAL_ICONS_MAP = {
  cluster: 'hub',
  database: 'database',
  infobase: 'database',
  service: 'settings_suggest',
  key: 'vpn_key',
  server: 'dns',
  repositories: 'source',
  repository: 'source',
  search: 'search',
  refresh: 'refresh',
  sun: 'light_mode',
  moon: 'dark_mode',
  journal: 'menu_book',
  settings: 'settings',
  users: 'group',
  link: 'link',
  lock: 'lock',
  schedule: 'schedule',
  cpu: 'memory',
  'chevron-right': 'chevron_right',
  'chevron-down': 'expand_more',
  panel: 'dock_to_right',
  'arrow-left': 'arrow_back',
  copy: 'content_copy',
  radar: 'radar',
  chart: 'bar_chart',
  command: 'terminal',
  density: 'density_medium',
  filter: 'filter_alt',
  close: 'close',
  maximize: 'fullscreen',
  restore: 'fullscreen_exit',
  check: 'check_circle',
  ok: 'check_circle',
  warn: 'warning',
  warning: 'warning',
  error: 'error',
  delete: 'delete',
  edit: 'edit',
  add: 'add',
};

/** Иконка Google Material Symbols: icon('cluster') → <span class="material-symbols-outlined icon">hub</span>. */
function icon(name, cls = '') {
  const symbol = MATERIAL_ICONS_MAP[name] || name;
  const span = document.createElement('span');
  span.className = `material-symbols-outlined icon ${cls}`.trim();
  span.setAttribute('aria-hidden', 'true');
  span.textContent = symbol;
  return span;
}

function copyText(text, successMsg = 'Скопировано в буфер') {
  if (text === null || text === undefined) return;
  const str = String(text).trim();
  if (!str) {
    toast('Текст для копирования пуст', 'warn');
    return;
  }

  const fallback = () => {
    let ta = null;
    try {
      ta = document.createElement('textarea');
      ta.value = str;
      ta.setAttribute('readonly', '');
      ta.style.position = 'fixed';
      ta.style.top = '0';
      ta.style.left = '0';
      ta.style.width = '2em';
      ta.style.height = '2em';
      ta.style.padding = '0';
      ta.style.border = 'none';
      ta.style.outline = 'none';
      ta.style.boxShadow = 'none';
      ta.style.background = 'transparent';
      ta.style.opacity = '0.01';
      ta.style.zIndex = '99999';
      document.body.appendChild(ta);
      ta.focus();
      ta.select();
      ta.setSelectionRange(0, str.length);
      const ok = document.execCommand('copy');
      if (ok) {
        toast(successMsg, 'ok');
      } else {
        toast('Не удалось скопировать', 'error');
      }
    } catch {
      toast('Буфер обмена недоступен', 'error');
    } finally {
      if (ta && ta.parentNode) ta.parentNode.removeChild(ta);
    }
  };

  if (window.isSecureContext && navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
    navigator.clipboard.writeText(str).then(
      () => toast(successMsg, 'ok'),
      () => fallback()
    );
  } else {
    fallback();
  }
}

const storage = {
  userKey(key) {
    const user = (state.me?.name || '').split('\\').pop().trim().toLowerCase();
    return user ? `u:${user}:${key}` : key;
  },
  get(key, fallback) {
    try {
      const uKey = this.userKey(key);
      const raw = localStorage.getItem(uKey);
      if (raw !== null) return JSON.parse(raw);
      const legacy = localStorage.getItem(key);
      return legacy === null ? fallback : JSON.parse(legacy);
    } catch {
      return fallback;
    }
  },
  set(key, value) {
    try { localStorage.setItem(this.userKey(key), JSON.stringify(value)); } catch { /* приватный режим */ }
  },
  remove(key) {
    try {
      localStorage.removeItem(this.userKey(key));
      localStorage.removeItem(key);
    } catch { /* приватный режим */ }
  },
};

const EMPTY_DATE_YEAR = 1;

function parseDate(value) {
  if (!value) return null;
  const date = new Date(value);
  return Number.isNaN(date.getTime()) || date.getFullYear() <= EMPTY_DATE_YEAR ? null : date;
}

const pad = n => String(n).padStart(2, '0');

function fmtDate(value) {
  const d = parseDate(value);
  return d ? `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}` : '';
}

/** Значение для input[type=datetime-local] без перевода в UTC. */
function toLocalInput(value) {
  const d = parseDate(value);
  return d ? `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}` : '';
}

function fromLocalInput(value) {
  return value ? `${value}:00` : '0001-01-01T00:00:00';
}

const fmtBool = v => (v ? 'Да' : 'Нет');
const fmtNum = v => (v === null || v === undefined || v === '' ? '' : Number(v).toLocaleString('ru-RU'));
const fmtFixed = (v, digits = 3) => (v === null || v === undefined ? '' : Number(v).toFixed(digits));

function fmtBytes(v) {
  if (!v) return '0';
  const units = ['Б', 'КБ', 'МБ', 'ГБ', 'ТБ'];
  let value = Number(v);
  let unit = 0;
  while (Math.abs(value) >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`;
}

/** Длительности RAS приходят в миллисекундах. */
const fmtMs = v => (v ? (Number(v) / 1000).toLocaleString('ru-RU', { maximumFractionDigits: 3 }) : '0');

const APP_NAMES = {
  '1CV8': 'Толстый клиент',
  '1CV8C': 'Тонкий клиент',
  WebClient: 'Веб-клиент',
  Designer: 'Конфигуратор',
  COMConnection: 'COM-соединение',
  COMConsole: 'COM-администратор',
  WSConnection: 'Web-сервис',
  HTTPServiceConnection: 'HTTP-сервис',
  ODataConnection: 'OData',
  BackgroundJob: 'Фоновое задание',
  JobScheduler: 'Планировщик заданий',
  SrvrConsole: 'Консоль кластера',
  RAS: 'Сервер администрирования',
  WebServerExtension: 'Модуль веб-сервера',
  MobileClient: 'Мобильный клиент',
  Debugger: 'Отладчик',
};
const fmtApp = v => APP_NAMES[v] || v || '';

/** Цвет бейджа приложения: пользователи — синий, фон — фиолетовый, разработка — янтарь, интеграции — мятный. */
const APP_TONES = {
  '1CV8': 'info', '1CV8C': 'info', WebClient: 'info', MobileClient: 'info',
  Designer: 'warn', Debugger: 'warn',
  BackgroundJob: 'violet', JobScheduler: 'violet',
  COMConnection: 'ok', WSConnection: 'ok', HTTPServiceConnection: 'ok', ODataConnection: 'ok',
};
const appTone = v => APP_TONES[v] || 'muted';

function badge(text, tone = 'muted') {
  return el('span', { class: `badge badge-${tone}` }, text);
}

const USE_NAMES = { 0: 'Не использовать', 1: 'Использовать', 2: 'Резервный' };

const DBMS_TYPES = ['MSSQLServer', 'PostgreSQL', 'IBMDB2', 'OracleDatabase'];

function toast(message, kind = '') {
  const node = el('div', { class: `toast ${kind}` }, message);
  $('#toastRoot').append(node);
  setTimeout(() => node.remove(), kind === 'error' ? 9000 : 4000);
}

/** Строка статуса в подвале; kind: '' | 'ok' | 'error' — цвет точки. */
function setStatus(text, kind = '') {
  $('#statusText').textContent = text;
  $('#statusDot').className = `status-dot ${kind}`;
}

// ---------- Состояние ----------

const state = {
  me: { name: '', role: 'None' },
  tree: [],
  treeLoadedAt: null,
  treeLoadFailed: false,
  infobases: new Map(),                      // `${serverKey}|${clusterId}` -> InfobaseSummary[]
  infobaseErrors: new Map(),                 // `${serverKey}|${clusterId}` -> текст ошибки списка баз
  dbmsChecks: new Map(),                     // `${serverKey}|${clusterId}` -> { [ibId]: DbmsCheckResult }
  infobasesLoading: null,
  keys: null,                                // LicenseReport: службы и мониторы серверов ключей
  keysError: '',
  keysLoading: null,
  keysView: null,
  repositories: null,                        // RepositoryReport: адреса всех хранилищ
  repositoriesError: '',
  repositoriesLoading: null,
  repositoriesView: null,
  selected: storage.get('tree:selected', null),
  view: storage.get('home:view', 'clusters'),
  env: storage.get('home:env', 'ALL'),
  hideOffline: storage.get('nav:hideOffline', false),
  homeGrids: {},
  discovery: null,
  discoveryBusy: false,
  registry: null,
  discoveryWatch: null,
  refreshCurrent: null,
  refreshTimer: null,
};

const ROLE_LEVEL = { None: 0, Viewer: 1, Operator: 2, Admin: 3 };
const can = role => ROLE_LEVEL[state.me.role] >= ROLE_LEVEL[role];

/** Роль на кластере из дерева (правила доступа бывают на отдельные кластеры); без данных — общая роль пользователя. */
function clusterRole(serverKey, clusterId, infobaseId = null) {
  if (state.me.isSuperAdmin) return 'Admin';
  const id = String(clusterId || '').toLowerCase();
  const cluster = findServer(serverKey)?.clusters?.find(c => c.id.toLowerCase() === id);
  const role = cluster?.role || 'None';
  if (infobaseId && ROLE_LEVEL[role] < ROLE_LEVEL.Operator
      && cluster?.operatorInfobaseIds?.some(base => base.toLowerCase() === infobaseId.toLowerCase())) {
    return 'Operator';
  }
  return role;
}
/** Роль на весь сервер (службы Windows, агент): правила на отдельные кластеры её не дают. */
function serverRole(serverKey) {
  if (state.me.isSuperAdmin) return 'Admin';
  return findServer(serverKey)?.role || 'None';
}
const canOn = (ctx, role) => ROLE_LEVEL[ctx?.clusterId ? clusterRole(ctx.serverKey, ctx.clusterId, ctx.infobaseId)
  : ctx?.serverKey ? serverRole(ctx.serverKey) : state.me.role] >= ROLE_LEVEL[role];

const clusterUrl = (serverKey, clusterId) => `/api/servers/${encodeURIComponent(serverKey)}/clusters/${clusterId}`;
const cacheKey = (serverKey, clusterId) => `${serverKey}|${clusterId}`;

function findServer(serverKey) {
  if (!serverKey) return null;
  const s = String(serverKey).trim().toLowerCase();
  let found = state.tree.find(n => n.server.key.toLowerCase() === s);
  if (found) return found;
  if (!s.includes(':')) {
    found = state.tree.find(n => n.server.key.toLowerCase() === `${s}:1545`);
    if (found) return found;
  }
  const sHost = s.split(':')[0];
  const sShort = sHost.split('.')[0];
  const sPort = parseInt(s.split(':')[1], 10) || 0;

  // 1a. Поиск по совпадению хоста и порта RAS (например ras-example:9003)
  if (sPort) {
    found = state.tree.find(n => {
      const nHost = (n.server.host || '').toLowerCase();
      const nShort = nHost.split('.')[0];
      const hostMatch = nHost === sHost || nShort === sShort;
      const portMatch = n.server.port === sPort || (n.server.key && n.server.key.toLowerCase().endsWith(`:${sPort}`));
      return hostMatch && portMatch;
    });
    if (found) return found;
  }

  // 1b. Поиск по порту кластера 1С (если в ссылке указан хост и порт кластера 1С, например ras-example:9001 или ras-dev:1541)
  if (sPort) {
    found = state.tree.find(n => {
      const nHost = (n.server.host || '').toLowerCase();
      const nShort = nHost.split('.')[0];
      const hostMatch = nHost === sHost || nShort === sShort;
      return hostMatch && (n.clusters || []).some(c => c.port === sPort);
    });
    if (found) return found;
  }

  // 2. Поиск по совпадению хоста или короткого имени хоста (без доменного суффикса example.org)
  found = state.tree.find(n => {
    const nHost = (n.server.host || '').toLowerCase();
    const nShort = nHost.split('.')[0];
    return nHost === sHost || nShort === sShort;
  });
  return found || null;
}

function findCluster(serverKey, clusterIdOrName) {
  const node = findServer(serverKey);
  if (!node || !node.clusters || !node.clusters.length) return null;
  if (!clusterIdOrName) return node.clusters[0];
  const target = String(clusterIdOrName).trim().toLowerCase();
  return node.clusters.find(c =>
    c.id.toLowerCase() === target ||
    (c.alias && c.alias.toLowerCase() === target) ||
    (c.name && c.name.toLowerCase() === target) ||
    String(c.port) === target
  ) || node.clusters[0];
}

function serverTitle(node) {
  return node.server.description || node.server.key;
}

// ---------- API ----------

class ApiError extends Error {
  constructor(message, code, status) {
    super(message);
    this.code = code;
    this.status = status;
  }
}

/**
 * Запрос к API. ctx = {serverKey, clusterId, infobaseId}: при ответе credentials_required
 * показывается форма учётных данных и запрос повторяется.
 */
async function api(method, url, body, ctx = null, signal) {
  const allowCredentialPrompt = ctx?.serverKey && !(method === 'GET' && state.autoRefreshRunning);
  for (let attempt = 0; attempt < 4; attempt++) {
    // Заголовок защиты от CSRF: без него сервер отклоняет изменяющие запросы.
    const init = { method, signal, credentials: 'include', headers: { 'X-OneSCC-Request': '1' } };
    if (body !== undefined) {
      init.headers['Content-Type'] = 'application/json';
      init.body = typeof body === 'string' ? body : JSON.stringify(body);
    }

    const response = await fetch(url, init);
    if (response.status === 204) return null;
    const text = await response.text();
    let data = null;
    if (text) {
      try { data = JSON.parse(text); } catch { data = { message: text }; }
    }
    if (response.ok) return data;

    if (response.status === 401 && !url.includes('/api/auth/') && url !== '/api/me') {
      showLoginModal('Сеанс завершён. Войдите снова.');
      throw new ApiError('Сеанс завершён. Войдите снова.', 'unauthorized', 401);
    }

    if (response.status === 409 && data?.code === 'credentials_required' && allowCredentialPrompt) {
      const entered = await askCredentials(data.scope, ctx, data.message);
      if (entered) continue;
      throw new ApiError('Операция отменена: учётные данные не введены.', 'cancelled', 409);
    }
    throw new ApiError(data?.message || data?.title || `${response.status} ${response.statusText}`, data?.code, response.status);
  }
  throw new ApiError('Не удалось выполнить запрос: учётные данные не подошли.', 'credentials_required', 409);
}

// Один диалог учётных данных за раз; одинаковые запросы ждут общий результат.
let credentialPrompt = Promise.resolve();
const pendingPrompts = new Map();

function askCredentials(scope, ctx, message) {
  const key = `${scope}|${ctx.serverKey}|${ctx.clusterId || ''}|${scope === 'Infobase' ? ctx.infobaseId || '' : ''}`;
  if (pendingPrompts.has(key)) return pendingPrompts.get(key);
  const promise = credentialPrompt.then(() => showCredentialsDialog(scope, ctx, message));
  credentialPrompt = promise.catch(() => false);
  pendingPrompts.set(key, promise);
  promise.finally(() => pendingPrompts.delete(key));
  return promise;
}

function showCredentialsDialog(scope, ctx, message) {
  return new Promise(resolve => {
    const titles = {
      Agent: 'Администратор центрального сервера (агента)',
      Cluster: 'Администратор кластера',
      Infobase: 'Администратор информационной базы',
    };
    const cluster = ctx.clusterId ? findCluster(ctx.serverKey, ctx.clusterId) : null;
    const infobase = ctx.infobaseId
      ? (state.infobases.get(cacheKey(ctx.serverKey, ctx.clusterId)) || []).find(i => i.id === ctx.infobaseId)
      : null;
    const target = [ctx.serverKey, cluster?.name, scope === 'Infobase' ? infobase?.name : null].filter(Boolean).join(' / ');

    const user = el('input', { type: 'text', autocomplete: 'username' });
    const password = el('input', { type: 'password', autocomplete: 'current-password' });
    const remember = el('input', { type: 'checkbox', checked: true });
    const error = el('div', { class: 'modal-error' }, message || '');

    const modal = openModal({
      title: titles[scope] || 'Учётные данные',
      body: [
        el('div', { class: 'modal-note' }, target),
        error,
        el('div', { class: 'form-grid' },
          el('label', {}, 'Имя пользователя'), user,
          el('label', {}, 'Пароль'), password,
          el('label', { class: 'check' }, remember, 'Запомнить для моей учётной записи (зашифровано)')),
      ],
      buttons: [
        { text: 'Отмена', onClick: () => { resolve(false); return true; } },
        {
          text: 'Войти',
          cls: 'btn-accent',
          default: true,
          onClick: async () => {
            try {
              await api('POST', `/api/servers/${encodeURIComponent(ctx.serverKey)}/credentials`, {
                scope,
                clusterId: ctx.clusterId || '00000000-0000-0000-0000-000000000000',
                infobaseId: scope === 'Infobase' ? ctx.infobaseId : '00000000-0000-0000-0000-000000000000',
                user: user.value,
                password: password.value,
                remember: remember.checked,
              });
              resolve(true);
              if (scope === 'Cluster' && cluster && remember.checked) {
                cluster.hasSavedCredentials = true;
                renderOverview();
              }
              return true;
            } catch (e) {
              error.textContent = e.message;
              password.select();
              return false;
            }
          },
        },
      ],
      onDismiss: () => resolve(false),
    });
    setTimeout(() => user.focus(), 30);
    return modal;
  });
}

// ---------- Модальные окна и меню ----------

/** openModal({title, body, buttons:[{text, cls, default, onClick → bool|Promise<bool>}], wide, onDismiss}) */
function openModal({ title, body, buttons = [], wide = false, cls = '', onDismiss = null, rememberSize = true }) {
  const modalKey = (typeof title === 'string' ? title : '').toLowerCase().replace(/[^a-zа-я0-9]+/gu, '-').slice(0, 40);
  if (modalKey) {
    const existing = Array.from($('#modalRoot')?.children || []).find(b => b.querySelector(`[data-modal-key="${modalKey}"]`));
    if (existing) {
      return { close: () => existing.remove(), dialog: existing.querySelector('.modal') };
    }
  }

  const footer = el('div', { class: 'modal-footer' });
  const maxBtn = el('button', { class: 'modal-tool-btn', title: 'Развернуть / Восстановить' }, icon('maximize'));
  const closeBtn = el('button', { class: 'modal-tool-btn', title: 'Закрыть (Esc)' }, icon('close'));
  const header = el('div', { class: 'modal-header' },
    el('span', { class: 'modal-title-text' }, title),
    el('div', { class: 'modal-header-actions' }, maxBtn, closeBtn));
  const resizeR = el('div', { class: 'modal-resize-edge modal-resize-r' });
  const resizeB = el('div', { class: 'modal-resize-edge modal-resize-b' });
  const resizeHandle = el('div', { class: 'modal-resize-handle', title: 'Потяните для изменения размера' });
  const dialog = el('div', {
    class: `modal${wide ? ' wide' : ''}${cls ? ' ' + cls : ''}`,
    role: 'dialog',
    'aria-modal': 'true',
    'data-modal-key': modalKey || ''
  },
    header,
    el('div', { class: 'modal-body' }, body),
    footer,
    resizeR,
    resizeB,
    resizeHandle);
  const backdrop = el('div', { class: 'modal-backdrop' }, dialog);
  let closed = false;

  let ro = null;
  if (modalKey && rememberSize) {
    const saved = storage.get(`modal:${modalKey}:size`, null);
    if (saved?.width && saved?.height) {
      dialog.style.width = `${saved.width}px`;
      dialog.style.height = `${saved.height}px`;
    }
    if (typeof ResizeObserver !== 'undefined') {
      ro = new ResizeObserver(() => {
        if (!dialog.classList.contains('maximized') && dialog.offsetWidth >= 320 && dialog.offsetHeight >= 180) {
          storage.set(`modal:${modalKey}:size`, { width: dialog.offsetWidth, height: dialog.offsetHeight });
        }
      });
      ro.observe(dialog);
    }
  }

  const toggleMax = () => {
    const isMax = dialog.classList.toggle('maximized');
    if (isMax) {
      dialog.dataset.prevLeft = dialog.style.left || '';
      dialog.dataset.prevTop = dialog.style.top || '';
      dialog.dataset.prevPos = dialog.style.position || '';
      dialog.style.left = '';
      dialog.style.top = '';
      dialog.style.position = '';
    } else {
      if (dialog.dataset.prevPos) dialog.style.position = dialog.dataset.prevPos;
      if (dialog.dataset.prevLeft) dialog.style.left = dialog.dataset.prevLeft;
      if (dialog.dataset.prevTop) dialog.style.top = dialog.dataset.prevTop;
    }
    maxBtn.replaceChildren(icon(isMax ? 'restore' : 'maximize'));
  };
  maxBtn.onclick = e => { e.stopPropagation(); toggleMax(); };
  header.ondblclick = () => toggleMax();

  // Перемещение окна за заголовок (drag and drop)
  header.onmousedown = e => {
    if (dialog.classList.contains('maximized')) return;
    if (e.target.closest('.modal-header-actions')) return;
    if (e.button !== 0) return;
    e.preventDefault();

    const zoom = (typeof uiZoom === 'function' ? uiZoom() : 1) || 1;
    const rect = dialog.getBoundingClientRect();
    const grabOffsetX = (e.clientX - rect.left) / zoom;
    const grabOffsetY = (e.clientY - rect.top) / zoom;

    dialog.style.position = 'fixed';
    dialog.style.margin = '0';
    dialog.style.left = `${rect.left / zoom}px`;
    dialog.style.top = `${rect.top / zoom}px`;

    const onMove = ev => {
      const curMouseX = ev.clientX / zoom;
      const curMouseY = ev.clientY / zoom;
      const newLeft = curMouseX - grabOffsetX;
      const newTop = curMouseY - grabOffsetY;
      const maxLeft = (window.innerWidth / zoom) - dialog.offsetWidth;
      const maxTop = (window.innerHeight / zoom) - dialog.offsetHeight;
      dialog.style.left = `${Math.max(0, Math.min(maxLeft, Math.round(newLeft)))}px`;
      dialog.style.top = `${Math.max(0, Math.min(maxTop, Math.round(newTop)))}px`;
    };

    const onUp = () => {
      document.removeEventListener('mousemove', onMove);
      document.removeEventListener('mouseup', onUp);
    };

    document.addEventListener('mousemove', onMove);
    document.addEventListener('mouseup', onUp);
  };

  // Изменение размера мышью за края и угол
  const startResize = (edge, e) => {
    if (dialog.classList.contains('maximized')) return;
    if (e.button !== 0) return;
    e.preventDefault();
    e.stopPropagation();

    const startX = e.clientX;
    const startY = e.clientY;
    const startW = dialog.offsetWidth;
    const startH = dialog.offsetHeight;
    const zoom = typeof uiZoom === 'function' ? uiZoom() : 1;

    const onMove = ev => {
      if (edge.includes('r')) {
        const newW = Math.max(340, Math.min(window.innerWidth / zoom - (parseFloat(dialog.style.left) || 32), Math.round(startW + (ev.clientX - startX) / zoom)));
        dialog.style.width = `${newW}px`;
      }
      if (edge.includes('b')) {
        const newH = Math.max(200, Math.min(window.innerHeight / zoom - (parseFloat(dialog.style.top) || 32), Math.round(startH + (ev.clientY - startY) / zoom)));
        dialog.style.height = `${newH}px`;
      }
    };
    const onUp = () => {
      document.removeEventListener('mousemove', onMove);
      document.removeEventListener('mouseup', onUp);
      if (rememberSize && modalKey && dialog.offsetWidth >= 320 && dialog.offsetHeight >= 180) {
        storage.set(`modal:${modalKey}:size`, { width: dialog.offsetWidth, height: dialog.offsetHeight });
      }
    };
    document.addEventListener('mousemove', onMove);
    document.addEventListener('mouseup', onUp);
  };

  resizeR.onmousedown = e => startResize('r', e);
  resizeB.onmousedown = e => startResize('b', e);
  resizeHandle.onmousedown = e => startResize('rb', e);

  const close = () => {
    if (closed) return;
    closed = true;
    ro?.disconnect();
    backdrop.remove();
    document.removeEventListener('keydown', onKey);
  };
  closeBtn.onclick = e => {
    e.stopPropagation();
    onDismiss?.();
    close();
  };

  const run = async button => {
    const all = footer.querySelectorAll('button');
    all.forEach(b => { b.disabled = true; });
    try {
      const result = button.onClick ? await button.onClick() : true;
      if (result !== false) close();
    } finally {
      all.forEach(b => { b.disabled = false; });
    }
  };

  for (const button of buttons) {
    footer.append(el('button', { class: `btn ${button.cls || ''}`, onclick: () => run(button) }, button.text));
  }

  const onKey = e => {
    if (e.key === 'Escape') {
      onDismiss?.();
      close();
    } else if (e.key === 'Enter' && e.target.tagName !== 'TEXTAREA') {
      const def = buttons.find(b => b.default);
      if (def) {
        e.preventDefault();
        run(def);
      }
    }
  };
  document.addEventListener('keydown', onKey);
  $('#modalRoot').append(backdrop);
  return { close, dialog };
}

function confirmDialog(title, text, { okText = 'Выполнить', danger = false, extra = null, cls = '', rememberSize = true } = {}) {
  return new Promise(resolve => {
    openModal({
      title,
      cls, rememberSize,
      body: [el('div', {}, text), extra],
      buttons: [
        { text: 'Отмена', onClick: () => { resolve(false); return true; } },
        { text: okText, cls: danger ? 'btn-danger' : 'btn-accent', default: true, onClick: () => { resolve(true); return true; } },
      ],
      onDismiss: () => resolve(false),
    });
  });
}

function confirmWithPasswordDialog(title, text, { okText = 'Подтвердить удаление', danger = true, extra = null } = {}) {
  return new Promise(resolve => {
    const errorBox = el('div', { class: 'modal-error', style: 'display: none; margin-bottom: 12px;' });
    const passInput = el('input', {
      type: 'password',
      placeholder: 'Введите пароль вашей учетной записи',
      autocomplete: 'current-password',
      style: 'width: 100%; box-sizing: border-box;'
    });

    const passField = el('div', { class: 'form-grid', style: 'margin-top: 14px;' },
      ...formField('Пароль администратора', passInput)
    );

    const userName = state.me?.name || 'текущий администратор';

    openModal({
      title,
      body: [
        el('div', { class: 'alert-banner alert-banner-danger', style: 'margin-bottom: 14px;' },
          el('div', { class: 'alert-banner-content' },
            el('div', { class: 'alert-banner-title' }, icon('warn'), 'Внимание! Действие необратимо'),
            el('div', { style: 'white-space: pre-wrap; font-size: 13px; line-height: 1.5;' }, text)
          )
        ),
        extra,
        el('div', { style: 'font-size: 13px; color: var(--text-muted); margin-bottom: 8px;' },
          `Для выполнения операции требуется подтверждение паролем администратора (${userName}). Если пароль не указан или неверен, действие будет отменено.`
        ),
        errorBox,
        passField
      ],
      buttons: [
        { text: 'Отмена', onClick: () => { resolve(false); return true; } },
        {
          text: okText,
          cls: danger ? 'btn-danger' : 'btn-accent',
          default: true,
          onClick: async () => {
            const password = passInput.value?.trim();
            if (!password) {
              errorBox.textContent = 'Введите пароль вашей учетной записи для подтверждения';
              errorBox.style.display = 'block';
              passInput.focus();
              return false;
            }

            try {
              errorBox.style.display = 'none';
              const check = await api('POST', '/api/auth/verify-password', { password });
              if (check?.ok) {
                resolve(true);
                return true;
              }
              errorBox.textContent = check?.message || 'Неверный пароль. Операция отменена.';
              errorBox.style.display = 'block';
              return false;
            } catch (err) {
              errorBox.textContent = err.message || 'Ошибка проверки пароля. Удаление отменено.';
              errorBox.style.display = 'block';
              return false;
            }
          }
        }
      ],
      onDismiss: () => resolve(false)
    });

    setTimeout(() => passInput.focus(), 60);
  });
}

let contextMenuReturnFocus;

function showContextMenu(x, y, items, trigger = document.activeElement) {
  const menu = $('#contextMenu');
  hideContextMenu();
  contextMenuReturnFocus = trigger;
  menu.replaceChildren();
  for (const item of items) {
    if (item === '-') {
      if (menu.lastElementChild && menu.lastElementChild.tagName !== 'HR') menu.append(el('hr', { role: 'separator' }));
    } else if (item && !item.hidden) {
      menu.append(el('button', {
        type: 'button',
        role: 'menuitem',
        tabindex: '-1',
        class: item.danger ? 'danger' : '',
        title: item.title,
        disabled: item.disabled,
        onclick: () => { hideContextMenu(true); item.action(); },
      }, item.text));
    }
  }
  if (menu.lastElementChild?.tagName === 'HR') menu.lastElementChild.remove();
  if (!menu.childElementCount) { hideContextMenu(); return; }
  menu.classList.remove('hidden');
  if (trigger?.matches('[aria-controls="contextMenu"]')) trigger.setAttribute('aria-expanded', 'true');
  const rect = menu.getBoundingClientRect();
  // Меню масштабируется вместе с интерфейсом (CSS zoom), а координаты мыши — в пикселях окна.
  const zoom = uiZoom();
  menu.style.left = `${Math.max(4, Math.min(x, window.innerWidth - rect.width - 8)) / zoom}px`;
  menu.style.top = `${Math.max(4, Math.min(y, window.innerHeight - rect.height - 8)) / zoom}px`;
  menu.querySelector('button:not(:disabled)')?.focus({ preventScroll: true });
}

function uiZoom() {
  return Number(document.documentElement.style.getPropertyValue('--ui-zoom')) || 1;
}

function hideContextMenu(restoreFocus = false) {
  $('#contextMenu').classList.add('hidden');
  if (contextMenuReturnFocus?.matches('[aria-controls="contextMenu"]')) contextMenuReturnFocus.setAttribute('aria-expanded', 'false');
  if (restoreFocus && contextMenuReturnFocus?.isConnected) {
    contextMenuReturnFocus.focus({ preventScroll: true });
  }
  contextMenuReturnFocus = null;
}

function actionsMenu(label, items, compact = false) {
  return el('button', {
    type: 'button',
    class: 'btn btn-ghost section-menu',
    title: label,
    'aria-label': label,
    'aria-haspopup': 'menu',
    'aria-controls': 'contextMenu',
    'aria-expanded': 'false',
    onclick: e => {
      e.stopPropagation();
      const button = e.currentTarget;
      if (contextMenuReturnFocus === button) {
        hideContextMenu(true);
        return;
      }
      const rect = button.getBoundingClientRect();
      showContextMenu(rect.left, rect.bottom + 4, items, button);
    },
  }, icon('more_vert'), compact ? null : 'Действия');
}

function openContextMenuAtEvent(event, items, trigger) {
  event.preventDefault();
  const anchor = event.clientX === 0 && event.clientY === 0
    ? trigger.getBoundingClientRect()
    : null;
  showContextMenu(anchor?.left ?? event.clientX, anchor?.bottom ?? event.clientY, items, trigger);
}

$('#contextMenu').addEventListener('contextmenu', e => e.preventDefault());
$('#contextMenu').addEventListener('keydown', e => {
  if (e.key === 'Escape' || e.key === 'Tab') {
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
    }
    hideContextMenu(true);
    return;
  }
  if (!['ArrowUp', 'ArrowDown', 'Home', 'End'].includes(e.key)) return;
  e.preventDefault();
  const buttons = [...e.currentTarget.querySelectorAll('button:not(:disabled)')];
  const current = buttons.indexOf(document.activeElement);
  const next = {
    ArrowUp: (current + buttons.length - 1) % buttons.length,
    ArrowDown: (current + 1) % buttons.length,
    Home: 0,
    End: buttons.length - 1,
  }[e.key];
  buttons[next]?.focus();
});

document.addEventListener('pointerdown', e => {
  if (!e.target.closest('#contextMenu')) hideContextMenu();
});
document.addEventListener('click', e => {
  if (!e.target.closest('#contextMenu')) hideContextMenu();
  if (!e.target.closest('.popover') && !e.target.closest('[data-popover-trigger]')) {
    document.querySelectorAll('.popover').forEach(p => p.remove());
  }
});
window.addEventListener('blur', () => hideContextMenu());

// ---------- Выгрузка файлов ----------

function fileStamp() {
  const now = new Date();
  return `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}-${pad(now.getHours())}${pad(now.getMinutes())}`;
}

function downloadBlob(blob, name) {
  const link = el('a', { href: URL.createObjectURL(blob), download: name });
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320 ^ (c >>> 1) : c >>> 1;
    table[n] = c >>> 0;
  }
  return table;
})();

function crc32(bytes) {
  let c = 0xFFFFFFFF;
  for (let i = 0; i < bytes.length; i++) c = CRC_TABLE[(c ^ bytes[i]) & 0xFF] ^ (c >>> 8);
  return (c ^ 0xFFFFFFFF) >>> 0;
}

/** ZIP без сжатия (метод stored): xlsx — это ZIP с XML-частями, внешняя библиотека не нужна. */
function zipStored(files, type) {
  const encoder = new TextEncoder();
  const parts = [];
  const central = [];
  let offset = 0;
  for (const file of files) {
    const name = encoder.encode(file.name);
    const data = encoder.encode(file.data);
    const crc = crc32(data);
    const local = new DataView(new ArrayBuffer(30));
    local.setUint32(0, 0x04034b50, true);
    local.setUint16(4, 20, true);
    local.setUint16(6, 0x0800, true); // имена в UTF-8
    local.setUint16(12, 0x21, true); // 01.01.1980
    local.setUint32(14, crc, true);
    local.setUint32(18, data.length, true);
    local.setUint32(22, data.length, true);
    local.setUint16(26, name.length, true);
    parts.push(local, name, data);
    const entry = new DataView(new ArrayBuffer(46));
    entry.setUint32(0, 0x02014b50, true);
    entry.setUint16(4, 20, true);
    entry.setUint16(6, 20, true);
    entry.setUint16(8, 0x0800, true);
    entry.setUint16(14, 0x21, true);
    entry.setUint32(16, crc, true);
    entry.setUint32(20, data.length, true);
    entry.setUint32(24, data.length, true);
    entry.setUint16(28, name.length, true);
    entry.setUint32(42, offset, true);
    central.push(entry, name);
    offset += 30 + name.length + data.length;
  }
  const size = central.reduce((sum, part) => sum + part.byteLength, 0);
  const end = new DataView(new ArrayBuffer(22));
  end.setUint32(0, 0x06054b50, true);
  end.setUint16(8, files.length, true);
  end.setUint16(10, files.length, true);
  end.setUint32(12, size, true);
  end.setUint32(16, offset, true);
  return new Blob([...parts, ...central, end], { type });
}

const xmlText = value => String(value)
  .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F]/g, '')
  .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

function xlsxColumn(index) {
  let name = '';
  for (let n = index + 1; n > 0; n = Math.floor((n - 1) / 26)) name = String.fromCharCode(65 + ((n - 1) % 26)) + name;
  return name;
}

/** Один лист: жирная закреплённая шапка, автофильтр, ширина колонок по содержимому; числа — числами. */
function xlsxBlob(header, rows) {
  const cell = (value, ref, style = '') => (typeof value === 'number'
    ? `<c r="${ref}"${style}><v>${value}</v></c>`
    : `<c r="${ref}" t="inlineStr"${style}><is><t xml:space="preserve">${xmlText(value ?? '')}</t></is></c>`);
  const widths = header.map((title, i) => Math.min(60, Math.max(8, String(title).length + 2,
    ...rows.slice(0, 500).map(r => String(r[i] ?? '').length + 1))));
  const last = `${xlsxColumn(Math.max(0, header.length - 1))}${rows.length + 1}`;
  const sheetRows = [
    `<row r="1">${header.map((title, i) => cell(title, `${xlsxColumn(i)}1`, ' s="1"')).join('')}</row>`,
    ...rows.map((row, r) => `<row r="${r + 2}">${row.map((value, i) => cell(value, `${xlsxColumn(i)}${r + 2}`)).join('')}</row>`),
  ];
  const ns = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main';
  const rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const head = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>';
  return zipStored([
    {
      name: '[Content_Types].xml',
      data: `${head}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">`
        + '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
        + '<Default Extension="xml" ContentType="application/xml"/>'
        + '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
        + '<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>'
        + '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>'
        + '</Types>',
    },
    {
      name: '_rels/.rels',
      data: `${head}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">`
        + `<Relationship Id="rId1" Type="${rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>`,
    },
    {
      name: 'xl/workbook.xml',
      data: `${head}<workbook xmlns="${ns}" xmlns:r="${rel}"><sheets><sheet name="Данные" sheetId="1" r:id="rId1"/></sheets>`
        + `<definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">'Данные'!$A$1:$${last.replace(/(\d+)$/, m => '$' + m)}</definedName></definedNames></workbook>`,
    },
    {
      name: 'xl/_rels/workbook.xml.rels',
      data: `${head}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">`
        + `<Relationship Id="rId1" Type="${rel}/worksheet" Target="worksheets/sheet1.xml"/>`
        + `<Relationship Id="rId2" Type="${rel}/styles" Target="styles.xml"/></Relationships>`,
    },
    {
      name: 'xl/styles.xml',
      data: `${head}<styleSheet xmlns="${ns}">`
        + '<fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>'
        + '<fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>'
        + '<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>'
        + '<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>'
        + '<cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs>'
        + '<cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>',
    },
    {
      name: 'xl/worksheets/sheet1.xml',
      data: `${head}<worksheet xmlns="${ns}">`
        + '<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>'
        + `<cols>${widths.map((w, i) => `<col min="${i + 1}" max="${i + 1}" width="${w}" customWidth="1"/>`).join('')}</cols>`
        + `<sheetData>${sheetRows.join('')}</sheetData><autoFilter ref="A1:${last}"/></worksheet>`,
    },
  ], 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
}

/** Список баз 1С (.v8i) на несколько баз — как V8iBuilder на сервере. */
function v8iList(items) {
  const clean = v => String(v).replace(/[\r\n]/g, ' ');
  return items.map(({ name, host, port, id }) => {
    const server = !port || port === 1541 ? host : `${host}:${port}`;
    return [`[${clean(name).replace(/\[/g, '(').replace(/\]/g, ')')}]`,
      `Connect=Srvr="${clean(server).replace(/"/g, '""')}";Ref="${clean(name).replace(/"/g, '""')}";`,
      `ID=${id}`, 'OrderInList=0', 'Folder=/', 'OrderInTree=0', 'External=0', 'ClientConnectionSpeed=Normal', 'App=Auto', 'WA=1', 'Version=8.3', ''].join('\r\n');
  }).join('\r\n');
}

// ---------- Таблица ----------

const compareNaturalRu = new Intl.Collator('ru', { numeric: true }).compare;

/**
 * Таблица с поиском, отбором по значению, сортировкой, выбором колонок и выгрузкой в CSV.
 * columns: [{key, title, get(row), fmt(value,row), cls(row), num, hidden}]
 */
class DataGrid {
  constructor({ id, columns, rowKey, selectable = false, contextItems = null, onOpen = null, toolbar = [], filters = [], title = null, details = true, emptyIcon = null, emptyTitle = null, emptySubtitle = null }) {
    this.id = id;
    this.columns = columns;
    this.rowKey = rowKey;
    this.selectable = selectable;
    this.title = title || (row => `${this.columns[0].title}: ${this.text(this.columns[0], row)}`);
    this.details = details;
    this.contextItems = contextItems;
    this.onOpen = onOpen;
    this.emptyIcon = emptyIcon;
    this.emptyTitle = emptyTitle;
    this.emptySubtitle = emptySubtitle;
    this.rows = [];
    this.selected = new Set();
    this.search = '';
    this.filters = [];
    this.sort = storage.get(`grid:${id}:sort`, null);
    this.widths = storage.get(`grid:${id}:widths`, null);
    const defaultHidden = columns.filter(c => c.hidden).map(c => c.key);
    this.hidden = new Set(storage.get(`grid:${id}:hidden`, defaultHidden));
    this.density = storage.get(`grid:${id}:density`, null);
    this.scale = storage.get(`grid:${id}:scale`, null);

    this.searchInput = el('input', { type: 'search', placeholder: 'Поиск по всем колонкам…' });
    this.searchInput.addEventListener('input', () => {
      this.search = this.searchInput.value.trim().toLowerCase();
      this.renderBody();
    });
    this.chips = el('div', { class: 'chips' });
    this.table = el('table', { class: this.density ? `grid density-${this.density}` : 'grid' });
    this.footer = el('div', { class: 'grid-footer' });

    const viewButton = el('button', {
      class: 'btn',
      'data-popover-trigger': '1',
      title: 'Масштаб и плотность этой таблицы',
      onclick: e => { e.stopPropagation(); this.showViewMenu(e.currentTarget); },
    }, icon('density'), 'Вид ▾');

    const columnsButton = el('button', { class: 'btn', 'data-popover-trigger': '1', onclick: e => this.showColumns(e) }, 'Колонки');
    const exportButton = el('button', {
      class: 'btn',
      title: 'Выгрузить таблицу: Excel, CSV или в буфер обмена',
      onclick: e => { e.stopPropagation(); this.showExportMenu(e.currentTarget); },
    }, 'Экспорт ▾');

    this.element = el('div', { class: columns.some(c => c.key === 'mainReason') ? 'grid-wrap problem-grid' : 'grid-wrap' },
      el('div', { class: 'grid-toolbar' }, this.searchInput, filters, this.chips, el('div', { class: 'spacer' }), toolbar, viewButton, columnsButton, exportButton),
      el('div', { class: 'grid-scroll' }, this.table),
      this.footer);

    if (this.scale) this.element.style.setProperty('--grid-zoom', this.scale);

    this.table.addEventListener('contextmenu', e => this.onContextMenu(e));
    this.table.addEventListener('dblclick', e => {
      if (e.target.closest('button, a, input, select, textarea')) return;
      const row = this.rowFromEvent(e);
      if (!row) return;
      this.triggerOpen(row);
    });
    this.table.addEventListener('click', e => this.onClick(e));
  }

  visibleColumns() {
    const visible = this.columns.filter(c => !this.hidden.has(c.key));
    return visible.length ? visible : [this.columns[0]];
  }

  value(column, row) {
    return column.get ? column.get(row) : row[column.key];
  }

  text(column, row) {
    const value = this.value(column, row);
    if (column.fmt) return column.fmt(value, row);
    return value === null || value === undefined ? '' : String(value);
  }

  setRows(rows) {
    this.rows = rows || [];
    const keys = new Set(this.rows.map(r => this.rowKey(r)));
    for (const key of [...this.selected]) {
      if (!keys.has(key)) this.selected.delete(key);
    }

    const scrollEl = this.element?.querySelector('.grid-scroll');
    const prevScrollTop = scrollEl ? scrollEl.scrollTop : 0;
    const prevScrollLeft = scrollEl ? scrollEl.scrollLeft : 0;

    if (!this.table.tHead) {
      this.renderHead();
    }
    this.renderBody();

    if (scrollEl) {
      scrollEl.scrollTop = prevScrollTop;
      scrollEl.scrollLeft = prevScrollLeft;
      if (prevScrollTop > 0 || prevScrollLeft > 0) {
        requestAnimationFrame(() => {
          if (scrollEl) {
            if (scrollEl.scrollTop !== prevScrollTop) scrollEl.scrollTop = prevScrollTop;
            if (scrollEl.scrollLeft !== prevScrollLeft) scrollEl.scrollLeft = prevScrollLeft;
          }
        });
      }
    }
  }

  filteredRows() {
    let rows = this.rows;
    if (this.filters.length) {
      rows = rows.filter(row => this.filters.every(f => {
        const column = this.columns.find(c => c.key === f.key);
        const equal = column && this.text(column, row) === f.value;
        return f.exclude ? !equal : equal;
      }));
    }
    if (this.search) {
      const columns = this.visibleColumns();
      rows = rows.filter(row => columns.some(c => this.text(c, row).toLowerCase().includes(this.search)));
    }
    if (this.sort) {
      const column = this.columns.find(c => c.key === this.sort.key);
      if (column) {
        const dir = this.sort.dir;
        rows = [...rows].sort((a, b) => {
          const va = this.value(column, a);
          const vb = this.value(column, b);
          if (typeof va === 'number' && typeof vb === 'number') return (va - vb) * dir;
          return compareNaturalRu(String(va ?? ''), String(vb ?? '')) * dir;
        });
      }
    }
    return rows;
  }

  renderHead() {
    const tr = el('tr');
    if (this.selectable) {
      const all = el('input', { type: 'checkbox', title: 'Выбрать все отобранные' });
      this.selectAllCheckbox = all;
      all.addEventListener('change', () => {
        for (const row of this.filteredRows()) {
          const key = this.rowKey(row);
          if (all.checked) this.selected.add(key); else this.selected.delete(key);
        }
        this.renderBody();
      });
      tr.append(el('th', { class: 'check', dataset: { key: '__check' } }, all));
    }
    tr.append(el('th', { class: 'rownum', title: 'Номер строки', dataset: { key: '__num' } }, '№', this.resizer('__num')));
    for (const column of this.visibleColumns()) {
      const sortMark = this.sort?.key === column.key ? el('span', { class: 'sort' }, this.sort.dir > 0 ? '▲' : '▼') : null;
      const th = el('th', { class: column.num ? 'num' : '', title: column.hint || column.title, dataset: { key: column.key } }, column.title, sortMark, this.resizer(column.key));
      th.addEventListener('click', () => {
        if (this.resizedAt && Date.now() - this.resizedAt < 300) return;
        this.sort = this.sort?.key === column.key
          ? (this.sort.dir > 0 ? { key: column.key, dir: -1 } : null)
          : { key: column.key, dir: 1 };
        storage.set(`grid:${this.id}:sort`, this.sort);
        this.renderHead();
        this.renderBody();
      });
      tr.append(th);
    }
    if (this.details) tr.append(el('th', { class: 'info', title: 'Все поля строки', dataset: { key: '__info' } }, 'Инфо'));
    this.colgroup = el('colgroup', {}, [...tr.children].map(th => el('col', { dataset: { key: th.dataset.key } })));
    const tbody = this.table.tBodies[0] || el('tbody');
    this.table.replaceChildren(this.colgroup, el('thead', {}, tr), tbody);
    this.applyWidths();
  }

  /** Ручка на правой границе заголовка: перетаскивание меняет ширину, двойной щелчок возвращает автоширину всех колонок. */
  resizer(key) {
    const handle = el('span', { class: 'col-resizer', title: 'Потяните, чтобы изменить ширину. Двойной щелчок — автоширина' });
    handle.addEventListener('click', e => e.stopPropagation());
    handle.addEventListener('dblclick', e => {
      e.stopPropagation();
      this.widths = null;
      storage.set(`grid:${this.id}:widths`, null);
      this.applyWidths();
    });
    handle.addEventListener('mousedown', e => this.startResize(e, key));
    return handle;
  }

  startResize(e, key) {
    if (e.button !== 0) return;
    e.preventDefault();
    e.stopPropagation();
    // Первое перетаскивание фиксирует текущие ширины всех колонок, дальше таблица раскладывается по ним.
    const widths = { ...(this.widths || {}) };
    for (const th of this.table.tHead.rows[0].cells) {
      if (!widths[th.dataset.key]) widths[th.dataset.key] = th.offsetWidth;
    }
    this.widths = widths;
    this.applyWidths();
    const startX = e.clientX;
    const start = widths[key];
    const zoom = uiZoom();
    document.body.classList.add('resizing-col');
    const move = ev => {
      this.widths[key] = Math.max(36, Math.round(start + (ev.clientX - startX) / zoom));
      this.applyWidths();
    };
    const up = () => {
      document.removeEventListener('mousemove', move);
      document.removeEventListener('mouseup', up);
      document.body.classList.remove('resizing-col');
      this.resizedAt = Date.now();
      storage.set(`grid:${this.id}:widths`, this.widths);
    };
    document.addEventListener('mousemove', move);
    document.addEventListener('mouseup', up);
  }

  applyWidths() {
    const fixed = !!this.widths && !!this.colgroup;
    this.table.classList.toggle('fixed', fixed);
    if (!this.colgroup) return;
    this.table.classList.toggle('compact-problems', !fixed && this.element.classList.contains('problem-grid') && this.visibleColumns().length <= 5);
    let total = 0;
    for (const col of this.colgroup.children) {
      const width = fixed ? this.widths[col.dataset.key] || (col.dataset.key.startsWith('__') ? 48 : 140) : null;
      col.style.width = width ? `${width}px` : '';
      total += width || 0;
    }
    this.table.style.width = fixed ? `${total}px` : '';
  }

  renderBody() {
    const tbody = this.table.tBodies[0] || this.table.appendChild(el('tbody'));
    const rows = this.filteredRows();
    const columns = this.visibleColumns();
    const fragment = document.createDocumentFragment();
    this.visibleRows = rows;

    if (rows.length === 0 && (this.emptyTitle || this.emptyIcon)) {
      const colSpan = (this.selectable ? 1 : 0) + 1 + columns.length + (this.details ? 1 : 0);
      const cell = el('td', { class: 'grid-empty-cell', colspan: String(colSpan) },
        this.emptyIcon ? icon(this.emptyIcon) : null,
        el('div', { class: 'grid-empty-title' }, this.emptyTitle || 'Нет данных'),
        this.emptySubtitle ? el('div', { class: 'grid-empty-subtitle' }, this.emptySubtitle) : null
      );
      fragment.append(el('tr', { class: 'grid-empty-row' }, cell));
    }

    rows.forEach((row, index) => {
      const key = this.rowKey(row);
      const tr = el('tr', {
        tabindex: -1,
        class: [
          this.selected.has(key) ? 'selected' : '',
          this.onOpen ? 'row-clickable' : '',
        ].filter(Boolean).join(' '),
        dataset: { index: String(index) },
      });
      if (this.selectable) {
        tr.append(el('td', { class: 'check' }, el('input', { type: 'checkbox', checked: this.selected.has(key), dataset: { check: '1' } })));
      }
      tr.append(el('td', { class: 'rownum' }, String(index + 1)));
      for (const column of columns) {
        const text = this.text(column, row);
        const cls = [column.num ? 'num' : '', column.main ? 'cell-main' : '', column.cls ? column.cls(row) : ''].filter(Boolean).join(' ');
        const tone = text && column.badge ? column.badge(row) : '';
        const content = column.render ? column.render(row, text) : tone ? badge(text, tone) : text;
        tr.append(el('td', { class: cls, title: text, dataset: { key: column.key } }, content));
      }
      if (this.details) {
        tr.append(el('td', { class: 'info' }, el('button', { class: 'info-btn', type: 'button', dataset: { info: '1' }, title: 'Все поля строки' }, 'Инфо')));
      }
      fragment.append(tr);
    });
    tbody.replaceChildren(fragment);

    this.chips.replaceChildren(...this.filters.map((f, i) => {
      const column = this.columns.find(c => c.key === f.key);
      return el('span', { class: 'chip' },
        `${column?.title || f.key} ${f.exclude ? '≠' : '='} ${f.value || '(пусто)'}`,
        el('button', { title: 'Убрать отбор', onclick: () => { this.filters.splice(i, 1); this.renderBody(); } }, '×'));
    }));

    const parts = [['Всего', this.rows.length]];
    if (rows.length !== this.rows.length) parts.push(['Отобрано', rows.length]);
    if (this.selectable && this.selected.size) parts.push(['Выбрано', this.selected.size]);
    const hiddenCount = this.columns.length - this.visibleColumns().length;
    if (hiddenCount) parts.push(['Скрыто колонок', hiddenCount]);
    this.footer.replaceChildren(...parts.map(([label, value]) => el('span', {}, `${label}: `, el('b', {}, String(value)))));

    if (this.selectAllCheckbox) {
      const totalFiltered = rows.length;
      const selectedCount = rows.filter(r => this.selected.has(this.rowKey(r))).length;
      this.selectAllCheckbox.checked = totalFiltered > 0 && selectedCount === totalFiltered;
      this.selectAllCheckbox.indeterminate = selectedCount > 0 && selectedCount < totalFiltered;
    }
  }

  updateSelectionUi() {
    const trs = this.table.querySelectorAll('tbody tr:not(.grid-empty-row)');
    trs.forEach(tr => {
      const idx = Number(tr.dataset.index);
      const row = this.visibleRows ? this.visibleRows[idx] : null;
      if (!row) return;
      const key = this.rowKey(row);
      const isSel = this.selected.has(key);
      tr.classList.toggle('selected', isSel);
      const chk = tr.querySelector('input[type="checkbox"][data-check]');
      if (chk) chk.checked = isSel;
    });
    if (this.selectAllCheckbox && this.visibleRows) {
      const totalFiltered = this.visibleRows.length;
      const selectedCount = this.visibleRows.filter(r => this.selected.has(this.rowKey(r))).length;
      this.selectAllCheckbox.checked = totalFiltered > 0 && selectedCount === totalFiltered;
      this.selectAllCheckbox.indeterminate = selectedCount > 0 && selectedCount < totalFiltered;
    }
    const parts = [['Всего', this.rows.length]];
    if (this.visibleRows && this.visibleRows.length !== this.rows.length) parts.push(['Отобрано', this.visibleRows.length]);
    if (this.selectable && this.selected.size) parts.push(['Выбрано', this.selected.size]);
    const hiddenCount = this.columns.length - this.visibleColumns().length;
    if (hiddenCount) parts.push(['Скрыто колонок', hiddenCount]);
    this.footer.replaceChildren(...parts.map(([label, value]) => el('span', {}, `${label}: `, el('b', {}, String(value)))));
  }

  rowFromEvent(e) {
    const tr = e.target.closest('tbody tr');
    return tr ? this.visibleRows[Number(tr.dataset.index)] : null;
  }

  onClick(e) {
    const row = this.rowFromEvent(e);
    if (!row) return;

    if (e.target.closest('[data-info]')) {
      this.showDetails(row);
      return;
    }

    if (e.target.closest('button, a')) {
      return;
    }

    const key = this.rowKey(row);

    // Клик по чекбоксу выбора для групповых операций
    if (e.target.dataset.check || e.target.closest('.check')) {
      if (this.selectable) {
        if (e.target.checked !== undefined) {
          if (e.target.checked) this.selected.add(key); else this.selected.delete(key);
        } else {
          if (this.selected.has(key)) this.selected.delete(key); else this.selected.add(key);
        }
        this.updateSelectionUi();
      }
      return;
    }

    // Множественный выбор с зажатым Ctrl/Cmd/Shift
    if (e.ctrlKey || e.metaKey || e.shiftKey) {
      if (this.selectable) {
        if (this.selected.has(key)) this.selected.delete(key); else this.selected.add(key);
        this.updateSelectionUi();
      }
      return;
    }

    // Двойной клик по интервалу (гарантирует срабатывание на любой ОС и мыши)
    const now = Date.now();
    const isDouble = (now - (this._lastClickTime || 0) < 450) && (this._lastClickKey === key);
    this._lastClickTime = now;
    this._lastClickKey = key;

    if (isDouble) {
      this._lastClickTime = 0;
      this.triggerOpen(row);
      return;
    }

    // Обычный щелчок по строке с обработчиком onOpen (база, кластер, служба) открывает объект
    if (this.onOpen) {
      if (this.selectable) {
        this.selected = new Set([key]);
        this.updateSelectionUi();
      }
      this.onOpen(row);
      return;
    }

    if (this.selectable) {
      this.selected = new Set([key]);
      this.updateSelectionUi();
    }
  }

  selectedRows() {
    return this.rows.filter(r => this.selected.has(this.rowKey(r)));
  }

  onContextMenu(e) {
    const row = this.rowFromEvent(e);
    if (!row) return;
    const index = e.target.closest('tr').dataset.index;
    const anchor = e.target.closest('td') || e.target;
    const position = e.clientX === 0 && e.clientY === 0 ? anchor.getBoundingClientRect() : null;
    e.preventDefault();
    const key = this.rowKey(row);
    if (this.selectable && !this.selected.has(key)) {
      this.selected = new Set([key]);
      this.renderBody();
    }
    const td = e.target.closest('td');
    const column = this.columns.find(c => c.key === td?.dataset.key);
    const cellText = column ? this.text(column, row) : '';

    const items = [];
    const custom = this.contextItems ? this.contextItems(this.selectable ? this.selectedRows() : [row], row) : [];
    if (custom.length) items.push(...custom, '-');
    if (column) {
      items.push(
        { text: `Отбор: ${column.title} = ${cellText || '(пусто)'}`, action: () => { this.filters.push({ key: column.key, value: cellText }); this.renderBody(); } },
        { text: `Исключить: ${column.title} = ${cellText || '(пусто)'}`, action: () => { this.filters.push({ key: column.key, value: cellText, exclude: true }); this.renderBody(); } },
        { text: 'Копировать значение', action: () => copyText(cellText, 'Значение скопировано') },
      );
    }
    if (this.filters.length) {
      items.push({ text: 'Сбросить все отборы', action: () => { this.filters = []; this.renderBody(); } });
    }
    if (this.selectable && this.selected.size > 0) {
      items.push('-',
        { text: `Экспорт выбранных (${this.selected.size}) в Excel (.xlsx)`, action: () => this.exportXlsx(true) },
        { text: `Экспорт выбранных (${this.selected.size}) в JSON`, action: () => this.exportJson(true) }
      );
    } else {
      items.push('-',
        { text: 'Экспорт строки в JSON', action: () => this.exportJsonRow(row) }
      );
    }
    const trigger = this.table.tBodies[0]?.rows[Number(index)] || this.table;
    showContextMenu(position?.left ?? e.clientX, position?.bottom ?? e.clientY, items, trigger);
  }

  showColumns(e) {
    document.querySelectorAll('.popover').forEach(p => p.remove());
    const list = el('div');
    const save = () => {
      storage.set(`grid:${this.id}:hidden`, [...this.hidden]);
      this.renderHead();
      this.renderBody();
    };
    const renderList = () => {
      list.replaceChildren(...this.columns.map(column => {
        const box = el('input', { type: 'checkbox', checked: !this.hidden.has(column.key) });
        box.addEventListener('change', () => {
          if (box.checked) this.hidden.delete(column.key); else this.hidden.add(column.key);
          save();
        });
        return el('label', {}, box, column.title);
      }));
    };
    renderList();
    const popover = el('div', { class: 'popover' },
      el('div', { class: 'popover-actions' },
        el('button', { class: 'btn', onclick: () => { this.hidden.clear(); save(); renderList(); } }, 'Включить все'),
        el('button', {
          class: 'btn',
          onclick: () => { this.hidden = new Set(this.columns.slice(1).map(c => c.key)); save(); renderList(); },
        }, 'Выключить все'),
        el('button', {
          class: 'btn',
          onclick: () => { this.hidden = new Set(this.columns.filter(c => c.hidden).map(c => c.key)); save(); renderList(); },
        }, 'По умолчанию')),
      list);
    document.body.append(popover);
    const rect = e.target.getBoundingClientRect();
    const zoom = uiZoom();
    popover.style.top = `${(rect.bottom + 4) / zoom}px`;
    popover.style.left = `${Math.max(8, rect.right - popover.getBoundingClientRect().width) / zoom}px`;
  }

  showViewMenu(button) {
    const rect = button.getBoundingClientRect();
    const curDensity = this.density || storage.get('ui:tableDensity', 'normal');
    const curScale = this.scale || storage.get('ui:tableScale', '1');
    const mark = checked => (checked ? '✓ ' : '    ');

    showContextMenu(rect.left, rect.bottom + 4, [
      { text: '— Плотность строк —', disabled: true },
      {
        text: `${mark(curDensity === 'compact')}Компактная (26px)`,
        action: () => {
          this.density = 'compact';
          storage.set(`grid:${this.id}:density`, 'compact');
          this.table.className = 'grid density-compact';
        },
      },
      {
        text: `${mark(curDensity === 'normal')}Обычная (32px)`,
        action: () => {
          this.density = 'normal';
          storage.set(`grid:${this.id}:density`, 'normal');
          this.table.className = 'grid density-normal';
        },
      },
      {
        text: `${mark(curDensity === 'spacious')}Крупная (40px)`,
        action: () => {
          this.density = 'spacious';
          storage.set(`grid:${this.id}:density`, 'spacious');
          this.table.className = 'grid density-spacious';
        },
      },
      '-',
      { text: '— Масштаб таблицы —', disabled: true },
      ...['0.8', '0.9', '1', '1.1', '1.2'].map(s => ({
        text: `${mark(String(curScale) === s)}${Math.round(Number(s) * 100)} %`,
        action: () => {
          this.scale = s;
          storage.set(`grid:${this.id}:scale`, s);
          this.element.style.setProperty('--grid-zoom', s);
        },
      })),
      '-',
      {
        text: 'Сбросить к общим настройкам',
        disabled: !this.density && !this.scale,
        action: () => {
          this.density = null;
          this.scale = null;
          storage.remove(`grid:${this.id}:density`);
          storage.remove(`grid:${this.id}:scale`);
          this.table.className = 'grid';
          this.element.style.removeProperty('--grid-zoom');
        },
      },
    ]);
  }

  triggerOpen(row) {
    const now = Date.now();
    if (now - (this._lastOpenTime || 0) < 500) return;
    this._lastOpenTime = now;
    if (this.onOpen) {
      this.onOpen(row);
    } else if (this.details) {
      this.showDetails(row);
    }
  }

  /** Карточка строки: все колонки (включая скрытые) и прочие поля объекта, с поиском и копированием. */
  showDetails(row) {
    if (isSessionRecord(row)) {
      showSessionDiagnosticsModal(row, this);
      return;
    }
    this.showRawDetails(row);
  }

  showRawDetails(row) {
    const items = this.columns.map(column => ({
      key: column.title,
      value: this.text(column, row),
      hidden: this.hidden.has(column.key),
      mono: column.num || MONO_KEYS.has(column.key),
    }));

    // Поля ответа RAS, для которых нет колонки (например, вложенные лицензии) — тоже показываем.
    const covered = new Set(this.columns.map(c => c.key));
    for (const [key, value] of Object.entries(row)) {
      if (covered.has(key) || value === null || value === undefined) continue;
      let text;
      if (Array.isArray(value)) {
        text = value.map(v => (v && typeof v === 'object'
          ? (v.shortPresentation || v.fullPresentation || v.name || JSON.stringify(v))
          : String(v))).join('; ');
      } else if (typeof value === 'object') {
        text = JSON.stringify(value);
      } else if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T/.test(value)) {
        text = fmtDate(value);
      } else {
        text = String(value);
      }
      items.push({ key, value: text, hidden: false, mono: true, extra: true });
    }

    const list = el('div', { class: 'details-list' });
    const search = el('input', { type: 'search', placeholder: 'Поиск по полям…' });
    const render = () => {
      const q = search.value.trim().toLowerCase();
      list.replaceChildren();
      for (const item of items) {
        if (q && !`${item.key} ${item.value}`.toLowerCase().includes(q)) continue;
        list.append(
          el('div', { class: 'details-key' }, item.key, item.hidden ? el('span', { class: 'details-hidden-note' }, 'скрыта') : null),
          el('div', { class: `details-value${item.mono ? ' mono' : ''}` }, item.value || '—')
        );
      }
    };
    search.addEventListener('input', render);
    render();

    const copyAll = () => copyText(items.map(i => `${i.key}\t${i.value}`).join('\r\n'), 'Все поля скопированы');
    openModal({
      title: this.title(row) || 'Подробности',
      wide: true,
      body: [el('div', { class: 'details-toolbar' }, search, el('button', { class: 'btn', onclick: copyAll }, 'Копировать всё')), list],
      buttons: [{ text: 'Закрыть', cls: 'btn-accent', default: true }],
    });
    setTimeout(() => search.focus(), 30);
  }

  /** Строки для выгрузки: с учётом поиска, отборов и сортировки; onlySelected — только отмеченные. */
  exportRows(onlySelected) {
    const rows = this.filteredRows();
    return onlySelected ? rows.filter(r => this.selected.has(this.rowKey(r))) : rows;
  }

  showExportMenu(button) {
    const rect = button.getBoundingClientRect();
    const total = this.filteredRows().length;
    const selected = this.selectable ? this.exportRows(true).length : 0;
    showContextMenu(rect.left, rect.bottom + 4, [
      { text: `Excel (.xlsx): ${total} строк`, disabled: !total, action: () => this.exportXlsx(false) },
      { text: `Excel (.xlsx): только выбранные (${selected})`, hidden: !selected, action: () => this.exportXlsx(true) },
      { text: `JSON: ${total} строк`, disabled: !total, action: () => this.exportJson(false) },
      { text: `JSON: только выбранные (${selected})`, hidden: !selected, action: () => this.exportJson(true) },
      '-',
      { text: 'CSV для Excel (разделитель «;»)', disabled: !total, action: () => this.exportCsv(false) },
      { text: 'Копировать таблицу в буфер (TSV)', disabled: !total, action: () => this.copyTable(!!selected) },
      '-',
      { text: 'Все колонки в Excel (.xlsx)', disabled: !total, action: () => this.exportXlsx(false, true) },
      { text: 'Все колонки в JSON', disabled: !total, action: () => this.exportJson(false, true) },
    ]);
  }

  exportColumns(allColumns) {
    return allColumns ? this.columns : this.visibleColumns();
  }

  exportXlsx(onlySelected, allColumns = false) {
    const columns = this.exportColumns(allColumns);
    const rows = this.exportRows(onlySelected).map(row => columns.map(c => {
      const value = this.value(c, row);
      return c.num && typeof value === 'number' && Number.isFinite(value) ? value : this.text(c, row);
    }));
    downloadBlob(xlsxBlob(columns.map(c => c.title), rows), `${this.id}-${fileStamp()}.xlsx`);
  }

  exportJson(onlySelected, allColumns = false) {
    const columns = this.exportColumns(allColumns);
    const targetRows = this.exportRows(onlySelected);
    const data = targetRows.map(row => {
      const obj = {};
      for (const col of columns) {
        const val = this.value(col, row);
        const txt = this.text(col, row);
        if (col.num && typeof val === 'number' && Number.isFinite(val)) {
          obj[col.key || col.title] = val;
        } else if (typeof val === 'boolean') {
          obj[col.key || col.title] = val;
        } else if (txt !== '') {
          obj[col.key || col.title] = txt;
        } else {
          obj[col.key || col.title] = val ?? '';
        }
      }
      return obj;
    });
    downloadBlob(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json;charset=utf-8' }), `${this.id}-${fileStamp()}.json`);
  }

  exportJsonRow(row) {
    const columns = this.exportColumns(true);
    const obj = {};
    for (const col of columns) {
      const val = this.value(col, row);
      const txt = this.text(col, row);
      if (col.num && typeof val === 'number' && Number.isFinite(val)) {
        obj[col.key || col.title] = val;
      } else if (typeof val === 'boolean') {
        obj[col.key || col.title] = val;
      } else if (txt !== '') {
        obj[col.key || col.title] = txt;
      } else {
        obj[col.key || col.title] = val ?? '';
      }
    }
    downloadBlob(new Blob([JSON.stringify(obj, null, 2)], { type: 'application/json;charset=utf-8' }), `${this.id}-row-${fileStamp()}.json`);
  }

  exportCsv(onlySelected) {
    const columns = this.visibleColumns();
    const quote = s => (/[;"\r\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s);
    const lines = [columns.map(c => quote(c.title)).join(';')];
    for (const row of this.exportRows(onlySelected)) {
      lines.push(columns.map(c => quote(this.text(c, row))).join(';'));
    }
    downloadBlob(new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' }), `${this.id}-${fileStamp()}.csv`);
  }

  /** Текст с табуляцией: вставляется в Excel и 1С по ячейкам. */
  copyTable(onlySelected) {
    const columns = this.visibleColumns();
    const clean = s => s.replace(/[\t\r\n]+/g, ' ');
    const lines = [columns.map(c => clean(c.title)).join('\t'),
      ...this.exportRows(onlySelected).map(row => columns.map(c => clean(this.text(c, row))).join('\t'))];
    copyText(lines.join('\r\n'), `Скопировано строк: ${lines.length - 1}`);
  }
}

// ---------- Колонки таблиц ----------

/** Поля-идентификаторы, которые в карточке строки показываются моноширинным шрифтом. */
const MONO_KEYS = new Set(['id', 'pid', 'processPid', 'appServerHost', 'objectId', 'connectionId', 'processId', 'sessionId', 'infobaseId', 'port', 'agentPort', 'clusterPort']);

function sessionColumns(lookup) {
  return [
    { key: 'number', title: 'Номер сеанса', num: true, fmt: v => String(v) },
    { key: 'userName', title: 'Пользователь', main: true },
    { key: 'host', title: 'Компьютер' },
    {
      key: 'appServerHost',
      title: 'Рабочий сервер',
      hint: 'Рабочий сервер 1С (хост кластера), где выполняется рабочий процесс rphost данного сеанса',
      get: r => {
        if (r.appServerHost) return r.appServerHost;
        const p = lookup.processes.get(r.processId);
        if (p?.host) return p.host;
        if (lookup.processes.size > 0) {
          const first = lookup.processes.values().next().value;
          if (first?.host) return first.host;
        }
        if (state.selected?.serverKey) {
          const h = state.selected.serverKey.split(':')[0];
          if (h) return h;
        }
        return '';
      },
      render: (r, text) => {
        if (!text) return el('span', { class: 'text-muted' }, '—');
        const p = lookup.processes.get(r.processId) || (lookup.processes.size > 0 ? lookup.processes.values().next().value : null);
        const tip = p ? `Рабочий сервер: ${text} · rphost port ${p.port} (PID ${p.pid})` : `Рабочий сервер 1С: ${text}`;
        return el('span', { class: 'mono', title: tip }, text);
      },
    },
    {
      key: 'processPid',
      title: 'PID rphost (сервер)',
      num: true,
      hint: 'PID процесса rphost.exe на сервере 1С. В протоколе 1С клиентский PID на ПК пользователя отсутствует (сеанс выполняется в кластере)',
      get: r => {
        let p = lookup.processes.get(r.processId);
        if (!p && lookup.processes.size > 0) {
          p = lookup.processes.values().next().value;
        }
        return p?.pid || '';
      },
      render: (r, text) => {
        if (!text) {
          return el('span', { class: 'text-muted', title: 'Рабочий процесс rphost не назначен' }, '—');
        }
        const proc = lookup.processName(r.processId) || (lookup.processes.size > 0 ? lookup.processName(lookup.processes.values().next().value.id) : '');
        const tip = proc ? `Рабочий процесс кластера: ${proc}` : `PID процесса rphost: ${text} на сервере 1С`;
        return el('span', { class: 'mono', title: tip }, text);
      },
    },
    { key: 'infobase', title: 'Инфобаза', get: r => lookup.infobaseName(r.infobaseId) },
    { key: 'appId', title: 'Приложение', fmt: fmtApp, badge: r => appTone(r.appId) },
    { key: 'startedAt', title: 'Время начала', fmt: fmtDate },
    { key: 'lastActiveAt', title: 'Последняя активность', fmt: fmtDate },
    { key: 'hibernate', title: 'Спящий', fmt: fmtBool, hidden: true },
    { key: 'clientIpAddress', title: 'IP адрес клиента' },
    { key: 'process', title: 'Рабочий процесс (rphost)', get: r => lookup.processName(r.processId), hidden: true },
    { key: 'license', title: 'Лицензия', get: r => r.licenses?.[0]?.shortPresentation || '', hidden: true },
    { key: 'dbProcInfo', title: 'Соединение с СУБД' },
    { key: 'dbProcTook', title: 'Захвачено СУБД, с', num: true, fmt: fmtMs, hidden: true },
    { key: 'dbProcTookAt', title: 'Захвачено СУБД с', fmt: fmtDate, hidden: true },
    { key: 'blockedByDbms', title: 'Заблокировано СУБД', num: true, hidden: true },
    { key: 'blockedByLs', title: 'Заблокировано упр.', num: true, hidden: true },
    { key: 'callsAll', title: 'Вызовов (всего)', num: true, fmt: fmtNum },
    { key: 'callsLast5Min', title: 'Вызовов (5 мин)', num: true, fmt: fmtNum },
    { key: 'bytesAll', title: 'Объём данных (всего)', num: true, fmt: fmtBytes },
    { key: 'bytesLast5Min', title: 'Объём данных (5 мин)', num: true, fmt: fmtBytes },
    { key: 'dbmsBytesAll', title: 'Данных СУБД (всего)', num: true, fmt: fmtBytes },
    { key: 'dbmsBytesLast5Min', title: 'Данных СУБД (5 мин)', num: true, fmt: fmtBytes },
    { key: 'durationAll', title: 'Время вызовов (всего), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'durationLast5Min', title: 'Время вызовов (5 мин), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'durationCurrent', title: 'Время вызова (текущее), с', num: true, fmt: fmtMs },
    { key: 'durationAllDbms', title: 'Время СУБД (всего), с', num: true, fmt: fmtMs },
    { key: 'durationCurrentDbms', title: 'Время СУБД (текущее), с', num: true, fmt: fmtMs },
    { key: 'durationLast5MinDbms', title: 'Время СУБД (5 мин), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'memoryCurrent', title: 'Память (текущая)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'memoryLast5Min', title: 'Память (5 мин)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'memoryTotal', title: 'Память (всего)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'readCurrent', title: 'Чтение (текущее)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'readLast5Min', title: 'Чтение (5 мин)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'readTotal', title: 'Чтение (всего)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'writeCurrent', title: 'Запись (текущая)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'writeLast5Min', title: 'Запись (5 мин)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'writeTotal', title: 'Запись (всего)', num: true, fmt: fmtBytes, hidden: true },
    { key: 'cpuTimeCurrent', title: 'Процессор (текущее), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'cpuTimeLast5Min', title: 'Процессор (5 мин), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'cpuTimeTotal', title: 'Процессор (всего), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'currentServiceName', title: 'Текущий сервис', hidden: true },
    { key: 'durationCurrentService', title: 'Время сервиса (текущее), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'durationAllService', title: 'Время сервисов (всего), с', num: true, fmt: fmtMs, hidden: true },
    { key: 'dataSeparation', title: 'Разделение данных', hidden: true },
    { key: 'passiveSessionHibernateTime', title: 'Заснуть через, с', num: true, hidden: true },
    { key: 'hibernateSessionTerminateTime', title: 'Завершить через, с', num: true, hidden: true },
    { key: 'locale', title: 'Язык', hidden: true },
    { key: 'id', title: 'UUID', hidden: true },
    { key: 'connectionId', title: 'ID соединения ЖР', hidden: true },
  ];
}

function connectionColumns(lookup) {
  return [
    { key: 'number', title: 'Соединение', num: true, fmt: v => String(v) },
    { key: 'infobase', title: 'Инфобаза', get: r => lookup.infobaseName(r.infobaseId) },
    { key: 'sessionNumber', title: 'Сеанс', num: true, fmt: v => (v ? String(v) : '') },
    { key: 'host', title: 'Компьютер' },
    {
      key: 'processPid',
      title: 'PID rphost (сервер)',
      num: true,
      hint: 'PID процесса rphost.exe на сервере 1С',
      get: r => {
        let p = lookup.processes.get(r.processId);
        if (!p && lookup.processes.size === 1) {
          p = lookup.processes.values().next().value;
        }
        return p?.pid || '';
      },
      render: (r, text) => {
        if (!text) {
          return el('span', { class: 'text-muted', title: 'Рабочий процесс rphost не назначен' }, '—');
        }
        const proc = lookup.processName(r.processId) || (lookup.processes.size === 1 ? lookup.processName(lookup.processes.values().next().value.id) : '');
        const tip = proc ? `Рабочий процесс кластера: ${proc}` : `PID процесса rphost: ${text} на сервере 1С`;
        return el('span', { class: 'mono', title: tip }, text);
      },
    },
    { key: 'application', title: 'Приложение', fmt: fmtApp, badge: r => appTone(r.application) },
    { key: 'connectedAt', title: 'Подключено с', fmt: fmtDate },
    { key: 'process', title: 'Рабочий процесс', get: r => lookup.processName(r.processId) },
    { key: 'blockedByLs', title: 'Заблокировано упр.', num: true, hidden: true },
    { key: 'id', title: 'UUID', hidden: true },
  ];
}

function lockColumns(lookup) {
  const session = r => lookup.session(r.sessionId);
  return [
    { key: 'description', title: 'Описание' },
    { key: 'infobase', title: 'Инфобаза', get: r => lookup.infobaseName(session(r)?.infobaseId) },
    { key: 'sessionNumber', title: 'Сеанс', num: true, get: r => session(r)?.number ?? '' },
    { key: 'user', title: 'Пользователь', get: r => session(r)?.userName || '' },
    { key: 'host', title: 'Компьютер', get: r => session(r)?.host || '' },
    { key: 'app', title: 'Приложение', get: r => fmtApp(session(r)?.appId) },
    { key: 'lockedAt', title: 'Заблокировано с', fmt: fmtDate },
    { key: 'objectId', title: 'Объект', hidden: true },
    { key: 'connectionId', title: 'UUID соединения', hidden: true },
  ];
}

function fmtDurationMs(ms) {
  if (!ms || ms <= 0) return '0 с';
  const totalSec = Math.floor(ms / 1000);
  if (totalSec < 60) return `${totalSec} с`;
  const min = Math.floor(totalSec / 60);
  const sec = totalSec % 60;
  if (min < 60) return `${min} мин ${sec} с`;
  const hours = Math.floor(min / 60);
  return `${hours} ч ${min % 60} мин`;
}

const SERVICE_NAMES = {
  BackgroundJobService: 'Сервис фоновых заданий',
  SessionService: 'Сервис сеансов',
  DataSeparationService: 'Сервис разделения данных',
  TransactionService: 'Сервис транзакций',
  LockService: 'Сервис блокировок',
  EventLogService: 'Сервис журнала регистрации',
  FullTextSearchService: 'Сервис полнотекстового поиска',
  TimeService: 'Сервис времени',
  LicenseService: 'Сервис лицензирования',
  ExternalSessionManagerService: 'Сервис внешнего управления сеансами',
  ConfigurationRepositoryService: 'Сервис хранилища конфигурации',
};

function isSessionRecord(r) {
  if (!r || typeof r !== 'object') return false;
  return (r.number !== undefined || r.userName !== undefined) &&
         (r.appId !== undefined || r.processId !== undefined || r.connectionId !== undefined || r.issues !== undefined);
}

/**
 * Эвристический анализ сеансов и фоновых заданий 1С на предмет деградации производительности.
 * В результат попадают ТОЛЬКО сессии, превысившие критические лимиты (блокировки, CPU, RAM, висящие вызовы).
 */
function analyzeSessionProblems(sessions, lookup) {
  const profile = monitorProfile(state.tree.find(n => n.server.key === lookup?.serverKey));
  const limits = monitorLimits(profile,storage.get("monitor-limits",{}));
  if (!Array.isArray(sessions)) return [];
  const problems = [];

  for (const s of sessions) {
    const issues = [];
    let severityScore = 0;

    // 1. Блокировки СУБД (SQL Lock Wait / Deadlock)
    if (s.blockedByDbms > 0) {
      issues.push({
        type: 'dbms-lock',
        level: 'critical',
        label: 'Блокировка СУБД',
        calc: `Ожидает освобождения блокировки таблиц/строк в СУБД (blockedByDbms = ${s.blockedByDbms})`,
        impact: 'Блокирует транзакции в SQL, вызывает каскадные ожидания и замедление других пользователей',
        score: 100,
      });
      severityScore += 100;
    }

    // 2. Управляемые блокировки 1С
    if (s.blockedByLs > 0) {
      issues.push({
        type: 'ls-lock',
        level: 'warn',
        label: 'Ожидание блокировки 1С',
        calc: `Ожидает снятия управляемой блокировки пространства данных (blockedByLs = ${s.blockedByLs})`,
        impact: 'Приостановлено выполнение логики 1С до освобождения ресурса другим сеансом',
        score: 50,
      });
      severityScore += 50;
    }

    // 3. Время в СУБД и длительность захвата соединения — разные показатели.
    const dbTime = s.durationCurrentDbms || 0;
    if (dbTime >= limits.db[0]) {
      const isCrit = dbTime >= limits.db[1];
      const sec = (dbTime / 1000).toFixed(1);
      issues.push({
        type: 'long-db',
        level: isCrit ? 'critical' : 'warn',
        label: `СУБД ${sec} с`,
        calc: `Время в СУБД за текущий вызов: ${sec} с`,
        impact: 'Проверьте ожидания и блокировки в СУБД. За один вызов могло выполниться несколько запросов.',
        score: isCrit ? 80 : 40,
      });
      severityScore += isCrit ? 80 : 40;
    }

    // 4. Длительный текущий серверный вызов (зависший отчет или цикл)
    if (s.durationCurrent >= limits.call[0]) {
      const isCrit = s.durationCurrent >= limits.call[1];
      issues.push({
        type: 'long-call',
        level: isCrit ? 'critical' : 'warn',
        label: `Вызов ${fmtDurationMs(s.durationCurrent)}`,
        calc: `Сервер 1С непрерывно исполняет текущий вызов ${fmtDurationMs(s.durationCurrent)}`,
        impact: 'Поток rphost занят и не может обрабатывать другие запросы. Риск зависшего отчета или бесконечного цикла',
        score: isCrit ? 70 : 35,
      });
      severityScore += isCrit ? 70 : 35;
    }

    // 5. Высокая нагрузка ЦП (CPU Hog)
    const cpuVal = Math.max(s.cpuTimeLast5Min || 0, s.cpuTimeCurrent || 0);
    const cpuWindow = (s.cpuTimeCurrent || 0) > (s.cpuTimeLast5Min || 0) ? 'за вызов' : 'за 5 мин';
    if (cpuVal >= limits.cpu[0]) {
      const isCrit = cpuVal >= limits.cpu[1];
      const sec = (cpuVal / 1000).toFixed(1);
      issues.push({
        type: 'cpu-hog',
        level: isCrit ? 'critical' : 'warn',
        label: `ЦП ${sec} с ${cpuWindow}`,
        calc: `Затрачено ${sec} с процессорного времени ${cpuWindow}`,
        impact: 'Интенсивная утилизация вычислительных ядер сервера 1С. Создает лаги и конкуренцию за CPU для остальных пользователей',
        score: isCrit ? 60 : 30,
      });
      severityScore += isCrit ? 60 : 30;
    }

    // 6. Аномальный объем памяти (Memory leak / huge allocation)
    const memVal = Math.max(s.memoryCurrent || 0, s.memoryLast5Min || 0);
    if (memVal >= limits.ram[0]) {
      const isCrit = memVal >= limits.ram[1];
      issues.push({
        type: 'memory-hog',
        level: isCrit ? 'critical' : 'warn',
        label: `ОЗУ ${fmtBytes(memVal)}`,
        calc: `Выделенная память процесса сеанса: ${fmtBytes(memVal)}`,
        impact: 'Аномальный рабочий набор памяти в rphost. Риск аварийного сброса или падения процесса кластером по лимиту памяти (OOM)',
        score: isCrit ? 75 : 35,
      });
      severityScore += isCrit ? 75 : 35;
    }

    // 7. Аномальный объем чтения данных (Disk / DB Read Explosion)
    const readVal = Math.max(s.readLast5Min || 0, s.readCurrent || 0);
    if (readVal >= limits.read[0]) {
      const isCrit = readVal >= limits.read[1];
      issues.push({
        type: 'io-read',
        level: isCrit ? 'critical' : 'warn',
        label: `Чтение ${fmtBytes(readVal)}`,
        calc: `Чтение (максимум за вызов или 5 мин): ${fmtBytes(readVal)}`,
        impact: 'Интенсивное считывание данных с диска/СУБД, вымывание буферного пула кэша',
        score: isCrit ? 60 : 30,
      });
      severityScore += isCrit ? 60 : 30;
    }

    // 8. Спящий сеанс с ресурсами (Hibernate Holding)
    if (s.hibernate && (s.dbProcTook > 0 || s.durationCurrent > 0 || s.blockedByDbms > 0)) {
      issues.push({
        type: 'hibernate-holding',
        level: 'warn',
        label: 'Спящий держит ресурсы',
        calc: 'Сеанс в спящем режиме (hibernate), но удерживает дескриптор или блокировку',
        impact: 'Неэффективный расход ресурсов при отсутствии реальной активности',
        score: 40,
      });
      severityScore += 40;
    }

    if (issues.length > 0) {
      const isCritical = issues.some(i => i.level === 'critical') || severityScore >= 80;
      problems.push({
        ...s,
        issues,
        severity: isCritical ? 'critical' : 'warn',
        severityScore,
        mainReason: issues.map(i => i.label).join(' • '),
        calcSummary: issues.map(i => `[${i.label}]: ${i.calc}. Влияние: ${i.impact}`).join('\n\n'),
        whyBad: issues.map(i => i.impact).join('; '),
      });
    }
  }

  return problems.sort((a, b) => b.severityScore - a.severityScore);
}

function problemColumns(lookup) {
  const compact = new Set(['severity', 'mainReason', 'userName', 'infobase']);
  return [
    {
      key: 'severity',
      title: 'Уровень',
      render: r => {
        const isCrit = r.severity === 'critical';
        return el('span', {
          class: `problem-pill ${isCrit ? 'pill-crit' : 'pill-warn'}`,
          title: `Оценка критичности: ${r.severityScore} баллов. Чем выше балл, тем сильнее влияние на кластер.`,
        }, isCrit ? 'Критическая' : 'Внимание');
      }
    },
    {
      key: 'mainReason',
      title: 'Факторы проблемы',
      main: true,
      render: r => {
        const wrap = el('div', { class: 'problem-factors-list' });
        for (const issue of r.issues) {
          const isCrit = issue.level === 'critical';
          wrap.appendChild(el('span', {
            class: `problem-pill ${isCrit ? 'pill-crit' : 'pill-warn'}`,
            title: `${issue.calc}\n\nВлияние: ${issue.impact}`
          }, issue.label));
        }
        return wrap;
      }
    },
    {
      key: 'calcSummary',
      title: 'Расчет и влияние на систему',
      render: r => el('div', {
        class: 'problem-impact-cell',
        title: r.calcSummary
      }, r.whyBad)
    },
    {
      key: 'userName',
      title: 'Пользователь',
      render: (r, text) => {
        const isJob = r.appId === 'BackgroundJob';
        return el('div', {},
          el('div', { style: 'font-weight: 500;' }, text || (isJob ? 'Фоновое задание' : '—')),
          isJob ? el('span', { class: 'text-faint', style: 'font-size: 11px;' }, 'Фоновое задание 1С') : null
        );
      }
    },
    {
      key: 'appId',
      title: 'Приложение',
      fmt: fmtApp,
      badge: r => appTone(r.appId)
    },
    {
      key: 'infobase',
      title: 'Инфобаза',
      get: r => (r.lookup || lookup).infobaseName(r.infobaseId),
      render: (r, text) => el('a', {
        href: '#',
        class: 'table-nav-link',
        onclick: e => {
          e.preventDefault();
          select({ type: 'infobase', serverKey: r.serverKey || state.selected?.serverKey, clusterId: r.clusterId || state.selected?.clusterId, infobaseId: r.infobaseId });
        }
      }, text || r.infobaseId)
    },
    { key: 'host', title: 'Компьютер' },
    {
      key: 'appServerHost',
      title: 'Рабочий сервер',
      hint: 'Рабочий сервер 1С (хост кластера), где выполняется rphost данного сеанса',
      get: r => {
        if (r.appServerHost) return r.appServerHost;
        return (r.lookup || lookup).processes.get(r.processId)?.host || '';
      },
      render: (r, text) => text ? el('span', { class: 'mono' }, text) : '—',
      hidden: true
    },
    { key: 'number', title: '№ сеанса', num: true, fmt: v => String(v) },
    {
      key: 'durationCurrent',
      title: 'Текущий вызов',
      num: true,
      get: r => r.durationCurrent || 0,
      render: r => {
        if (!r.durationCurrent) return el('span', { class: 'text-muted' }, '—');
        const isCrit = r.issues.some(i=>i.type==='long-call' && i.level==='critical');
        return el('span', {
          class: `mono ${isCrit ? 'text-danger' : 'text-warn'}`,
          style: 'font-weight: 600;',
          title: `Длительность текущего вызова: ${r.durationCurrent} мс`
        }, fmtDurationMs(r.durationCurrent));
      }
    },
    {
      key: 'dbProcTook',
      title: 'Захват СУБД',
      num: true,
      get: r => r.dbProcTook || 0,
      render: r => {
        const val = r.dbProcTook || 0;
        if (!val) return el('span', { class: 'text-muted' }, '—');
        const isCrit = val >= 20000;
        return el('span', {
          class: `mono ${isCrit ? 'text-danger' : 'text-warn'}`,
          style: 'font-weight: 600;',
          title: `Время захвата СУБД: ${val} мс`
        }, `${(val / 1000).toFixed(1)} с`);
      }
    },
    {
      key: 'dbProcInfo',
      title: 'Запрос / СУБД',
      hint: 'Текущий выполняемый SQL-запрос или статус выполнения в СУБД',
      render: (r, text) => {
        if (text && text.trim()) {
          const short = text.length > 45 ? `${text.slice(0, 45)}…` : text;
          return el('span', { class: 'mono', title: text, style: 'cursor: pointer;' }, short);
        }
        if (r.durationCurrent >= 5000) {
          return el('span', { class: 'text-muted', title: 'RAS не передал данные запроса' }, 'Нет данных');
        }
        return el('span', { class: 'text-muted' }, '—');
      }
    },
    {
      key: 'cpuTimeLast5Min',
      title: 'ЦП (5 мин)',
      num: true,
      get: r => r.cpuTimeLast5Min || 0,
      render: r => {
        if (!r.cpuTimeLast5Min) return el('span', { class: 'text-muted' }, '—');
        const isCrit = r.issues.some(i=>i.type==='cpu-hog' && i.level==='critical');
        return el('span', {
          class: `mono ${isCrit ? 'text-danger' : 'text-warn'}`,
          style: 'font-weight: 600;',
          title: `Процессорное время за 5 мин: ${r.cpuTimeLast5Min} мс`
        }, `${(r.cpuTimeLast5Min / 1000).toFixed(1)} с`);
      }
    },
    {
      key: 'memoryCurrent',
      title: 'ОЗУ',
      num: true,
      get: r => Math.max(r.memoryCurrent || 0, r.memoryLast5Min || 0),
      render: r => {
        const val = Math.max(r.memoryCurrent || 0, r.memoryLast5Min || 0);
        if (!val) return el('span', { class: 'text-muted' }, '—');
        const isCrit = r.issues.some(i=>i.type==='memory-hog' && i.level==='critical');
        return el('span', {
          class: `mono ${isCrit ? 'text-danger' : 'text-warn'}`,
          style: 'font-weight: 600;',
          title: `Потребление памяти: ${fmtBytes(val)}`
        }, fmtBytes(val));
      }
    },
    {
      key: 'processPid',
      title: 'PID rphost',
      num: true,
      get: r => {
        return (r.lookup || lookup).processes.get(r.processId)?.pid || '';
      },
      render: (r, text) => text ? el('span', { class: 'mono' }, text) : '—'
    },
    {
      key: 'currentServiceName',
      title: 'Сервис 1С',
      hint: 'Текущий рабочий сервис кластера 1С',
      get: r => SERVICE_NAMES[r.currentServiceName] || r.currentServiceName || '',
      render: (r, text) => text ? el('span', { class: 'mono' }, text) : '—',
      hidden: true
    },
    {
      key: 'connectionId',
      title: 'ID соединения ЖР',
      hint: 'UUID соединения сеанса в Журнале Регистрации 1С',
      render: (r, text) => text ? el('span', { class: 'mono', style: 'font-size: 11px;' }, text) : '—',
      hidden: true
    }
  ].map(column => ({ ...column, hidden: !compact.has(column.key) }));
}

/**
 * Открытие диагностической модальной карточки сеанса 1С.
 * Подробно раскладывает состояние выполнения (SQL/BSL), параметры отбора для Журнала Регистрации 1С,
 * риски, нагрузку на ресурсы и быстрые действия (блокировки, прерывание, завершение).
 */
function showSessionDiagnosticsModal(row, grid) {
  const isJob = row.appId === 'BackgroundJob';
  const serverKey = row.serverKey || state.selected?.serverKey;
  const clusterId = row.clusterId || state.selected?.clusterId;
  const lookup = row.lookup || state.activeLookup;
  const ibName = (lookup?.infobaseName && lookup.infobaseName(row.infobaseId)) || row.infobaseName || row.infobase || '';
  const appProc = lookup?.processes?.get?.(row.processId);
  const appServer = row.appServerHost || appProc?.host || '';
  const rphostPid = appProc?.pid || '';

  // 1. Hero Block
  const heroIcon = el('div', { class: 'diag-hero-icon' }, icon(isJob ? 'service' : 'users'));
  const heroTitle = el('div', { class: 'diag-hero-title' },
    `Сеанс № ${row.number || '—'} · ${row.userName || (isJob ? 'Фоновое задание' : 'DefUser')}`,
    row.severity === 'critical' ? el('span', { class: 'problem-pill pill-crit' }, 'Критический') :
      (row.severity === 'warn' ? el('span', { class: 'problem-pill pill-warn' }, 'Внимание') : null)
  );
  const heroMeta = el('div', { class: 'diag-hero-meta' },
    `Инфобаза: ${ibName || row.infobaseId || '—'} · Начало: ${fmtDate(row.startedAt)} · Активность: ${fmtDate(row.lastActiveAt)}`
  );

  const heroBadges = el('div', { class: 'diag-hero-badges' },
    el('span', { class: 'badge', style: 'background: var(--surface-3); font-weight: 500;' }, fmtApp(row.appId)),
    appServer ? el('span', { class: 'badge', style: 'background: var(--surface-3); font-family: var(--font-mono);' }, `Хост: ${appServer}`) : null,
    rphostPid ? el('span', { class: 'badge', style: 'background: var(--surface-3); font-family: var(--font-mono);' }, `PID: ${rphostPid}`) : null
  );

  const hero = el('div', { class: 'diag-hero' },
    el('div', { class: 'diag-hero-left' }, heroIcon, el('div', {}, heroTitle, heroMeta)),
    heroBadges
  );

  // 2. Section: Текущее состояние / выполнение в СУБД или 1С
  const stateSection = el('div', { class: 'diag-section' });
  const hasDbProc = Boolean(row.dbProcInfo && row.dbProcInfo.trim());
  const curDur = row.durationCurrent || 0;
  const dbDur = row.durationCurrentDbms || 0;

  stateSection.append(
    el('div', { class: 'diag-section-head' },
      el('h4', { class: 'diag-section-title' }, icon('cpu'), 'Текущее состояние и вызов (что происходит прямо сейчас)'),
      curDur > 0 ? el('span', { class: `mono ${curDur >= 60000 ? 'text-danger' : 'text-warn'}`, style: 'font-weight: 600; font-size: 12.5px;' }, `Вызов: ${fmtDurationMs(curDur)}`) : null
    )
  );

  if (hasDbProc) {
    const procInfo = row.dbProcInfo.trim();
    const isProcessId = /^\d+$/.test(procInfo);
    const isSql = isProcessId || /^(?:(?:--[^\n]*\n|\/\*[\s\S]*?\*\/)\s*)*(?:SELECT|WITH|INSERT|UPDATE|DELETE|MERGE|EXEC(?:UTE)?|DECLARE|SET|BEGIN|CALL)\b/i.test(procInfo);
    const query = isProcessId ? [
      'SELECT r.session_id, r.status, r.command, t.text',
      'FROM sys.dm_exec_requests AS r',
      'CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS t',
      'WHERE r.session_id = ' + procInfo + ';',
    ].join('\n') : procInfo;
    const label = isProcessId
      ? 'Процесс СУБД ' + procInfo + ' · проверка SQL Server'
      : isSql ? 'SQL текущего вызова' : 'Данные текущего вызова СУБД';
    const copyButton = el('button', { type: 'button', class: 'btn' },
      icon('copy'), isSql ? 'Скопировать SQL' : 'Скопировать данные');
    copyButton.addEventListener('click', () => copyText(query));
    const toolbar = el('div', { class: 'diag-query-toolbar' },
      el('span', {}, dbDur > 0 ? label + ' · СУБД за вызов: ' + fmtDurationMs(dbDur) : label), copyButton);
    const code = el('pre', { class: 'diag-code-box' }, query);
    stateSection.append(toolbar, isProcessId
      ? el('details', {}, el('summary', {}, 'Показать запрос для ручной проверки'), code) : code);
    if (isProcessId && state.me.isSuperAdmin && serverKey && clusterId && row.id && row.infobaseId) {
      const result = el('div', { class: 'sql-snapshot', role: 'status' });
      const read = el('button', { type: 'button', class: 'btn' }, 'Получить текущий SQL');
      toolbar.append(read);
      stateSection.append(result);
      read.addEventListener('click', async () => {
        read.disabled = true;
        result.textContent = 'Запрашиваем активность SQL Server…';
        try {
          const url = clusterUrl(serverKey, clusterId) + '/sessions/' + row.id + '/sql?infobaseId=' + row.infobaseId + '&spid=' + procInfo;
          const data = await api('GET', url, undefined, { serverKey, clusterId, infobaseId: row.infobaseId });
          result.textContent = data.message;
          if (!data.status) return;
          result.append(' · ' + new Date().toLocaleTimeString('ru-RU'),
            el('div', { class: 'diag-grid' },
              mkParam('Состояние', data.status + ' · ' + data.command),
              mkParam('Ожидание', data.waitType || 'Нет'),
              mkParam('Блокирующий SPID', data.blockingSessionId || 'Не указан'),
              mkParam('ЦП / прошло, мс', fmtNum(data.cpuMs) + ' / ' + fmtNum(data.elapsedMs)),
              mkParam('Логические чтения / записи', fmtNum(data.logicalReads) + ' / ' + fmtNum(data.writes))),
            el('pre', { class: 'diag-code-box' }, data.statement || 'Текст оператора недоступен.'));
        } catch (error) {
          result.textContent = error.message;
        } finally {
          read.disabled = false;
        }
      });
    }
  } else {
    stateSection.append(el('div', { class: 'diag-callout' }, icon('radar'),
      el('div', {}, 'RAS не передал текст запроса или идентификатор процесса СУБД.')));
  }

  // Сервис 1С
  const serviceName = SERVICE_NAMES[row.currentServiceName] || row.currentServiceName || 'Сеансовый вызов';
  const serviceDur = row.durationCurrentService || 0;
  stateSection.append(
    el('div', { class: 'diag-grid', style: 'margin-top: 4px;' },
      el('div', { class: 'diag-param' },
        el('span', { class: 'diag-param-label' }, 'СУБД за вызов / захват соединения'),
        el('span', { class: 'diag-param-value' }, fmtDurationMs(dbDur) + ' / ' + fmtDurationMs(row.dbProcTook || 0))),
      el('div', { class: 'diag-param' },
        el('span', { class: 'diag-param-label' }, 'Текущий сервис 1С'),
        el('span', { class: 'diag-param-value' }, `${serviceName}${serviceDur > 0 ? ` (${(serviceDur / 1000).toFixed(1)} с)` : ''}`)
      ),
      el('div', { class: 'diag-param' },
        el('span', { class: 'diag-param-label' }, 'Блокировка СУБД / Управляемая'),
        el('span', { class: 'diag-param-value' }, `${row.blockedByDbms ? 'Заблокирован СУБД' : 'Нет'} / ${row.blockedByLs ? 'Заблокирован 1С' : 'Нет'}`)
      ),
      el('div', { class: 'diag-param' },
        el('span', { class: 'diag-param-label' }, 'Рабочий процесс (rphost)'),
        el('span', { class: 'diag-param-value mono' }, `${appServer ? `${appServer}:` : ''}${appProc?.port || ''} (PID ${rphostPid || '—'})`)
      )
    )
  );

  // 3. Section: Параметры для Журнала Регистрации 1С (ЖР)
  const jrSection = el('div', { class: 'diag-section' });
  const jrFilterText = isJob
    ? `Отбор для Журнала Регистрации 1С:\r\n- Событие: Фоновое задание.Запуск\r\n- Сеанс: ${row.number}\r\n- Инфобаза: ${ibName} (${row.infobaseId})\r\n- ID соединения: ${row.connectionId || '—'}\r\n- UUID сеанса: ${row.id}\r\n- Сервер 1С: ${appServer} (rphost PID ${rphostPid})`
    : `Отбор для Журнала Регистрации 1С:\r\n- Сеанс: ${row.number}\r\n- Пользователь: ${row.userName}\r\n- Инфобаза: ${ibName} (${row.infobaseId})\r\n- ID соединения: ${row.connectionId || '—'}\r\n- Приложение: ${fmtApp(row.appId)}\r\n- Компьютер: ${row.host}\r\n- Дата: с ${fmtDate(row.startedAt)}`;

  const copyJrFilterBtn = el('button', {
    class: 'btn btn-accent btn-sm',
    style: 'gap: 4px; padding: 3px 8px; font-size: 11.5px;',
    onclick: () => {
      copyText(jrFilterText, 'Фильтр для Журнала Регистрации скопирован');
    }
  }, icon('copy'), ' Скопировать фильтр для ЖР');

  jrSection.append(
    el('div', { class: 'diag-section-head' },
      el('h4', { class: 'diag-section-title' }, icon('journal'), 'Контекст для поиска в Журнале Регистрации (ЖР 1С)'),
      copyJrFilterBtn
    )
  );

  if (isJob) {
    jrSection.append(
      el('div', { class: 'diag-callout diag-callout-info', style: 'margin-bottom: 2px;' },
        icon('radar'),
        el('div', {},
          el('div', { style: 'font-weight: 600; margin-bottom: 2px;' }, 'Как узнать, какое фоновое/регламентное задание зависло:'),
          el('div', {}, `В 1С откройте «Журнал регистрации» → «Установить отбор» → укажите в поле «Сеанс» номер `,
            el('b', { class: 'mono' }, String(row.number)),
            ` и событие `,
            el('b', {}, '«Фоновое задание.Запуск»'),
            `. В колонке «Данные» или в комментарии события будет записано точное имя процедуры общего модуля или регламентного задания.`)
        )
      )
    );
  }

  const copyParam = (text, name) => {
    copyText(text, `${name} скопирован`);
  };

  const mkParam = (label, value, isMono = false) => {
    const valText = value || '—';
    const copyBtn = value ? el('button', {
      class: 'diag-copy-btn',
      title: 'Скопировать',
      onclick: () => copyParam(String(value), label)
    }, icon('copy')) : null;

    return el('div', { class: 'diag-param' },
      el('span', { class: 'diag-param-label' }, label),
      el('span', { class: `diag-param-value${isMono ? ' mono' : ''}` },
        el('span', { style: 'overflow: hidden; text-overflow: ellipsis; white-space: nowrap;' }, valText),
        copyBtn
      )
    );
  };

  jrSection.append(
    el('div', { class: 'diag-grid' },
      mkParam('Номер сеанса (для фильтра ЖР)', row.number, true),
      mkParam('Пользователь', row.userName || (isJob ? 'Фоновое задание' : '—')),
      mkParam('ID соединения (connection)', row.connectionId, true),
      mkParam('UUID сеанса 1С', row.id, true),
      mkParam('Компьютер клиента / IP', `${row.host || '—'}${row.clientIpAddress ? ` (${row.clientIpAddress})` : ''}`),
      mkParam('Информационная база', `${ibName || '—'}${row.infobaseId ? ` [${row.infobaseId}]` : ''}`)
    )
  );

  // 4. Section: Факторы риска (если есть issues)
  let issuesSection = null;
  if (Array.isArray(row.issues) && row.issues.length > 0) {
    issuesSection = el('div', { class: 'diag-section' },
      el('div', { class: 'diag-section-head' },
        el('h4', { class: 'diag-section-title' }, icon('filter'), `Выявленные проблемы сеанса (${row.issues.length})`),
        el('span', { class: 'problem-pill pill-crit', style: 'font-weight: 600;' }, `Оценка риска: ${row.severityScore || 0}`)
      )
    );
    for (const issue of row.issues) {
      const isCrit = issue.level === 'critical';
      issuesSection.append(
        el('div', { class: 'diag-issue-card' },
          el('div', { class: 'diag-issue-head' },
            el('span', { class: 'diag-issue-title' }, issue.label),
            el('span', { class: `problem-pill ${isCrit ? 'pill-crit' : 'pill-warn'}` }, `+${issue.score} баллов`)
          ),
          el('div', { class: 'diag-issue-detail' }, issue.impact),
          el('div', { class: 'diag-issue-calc' }, `Расчёт: ${issue.calc}`)
        )
      );
    }
  }

  // 5. Section: Ресурсы и производительность
  const resSection = el('div', { class: 'diag-section' },
    el('div', { class: 'diag-section-head' },
      el('h4', { class: 'diag-section-title' }, icon('chart'), 'Нагрузка на ресурсы (ЦП, Память, Ввод-вывод, Вызовы)')
    ),
    el('div', { class: 'diag-grid' },
      mkParam('ЦП (текущее / 5 мин)', `${fmtMs(row.cpuTimeCurrent)} / ${fmtMs(row.cpuTimeLast5Min)}`),
      mkParam('Память (текущая / 5 мин)', `${fmtBytes(row.memoryCurrent)} / ${fmtBytes(row.memoryLast5Min)}`),
      mkParam('Чтение (текущее / 5 мин)', `${fmtBytes(row.readCurrent)} / ${fmtBytes(row.readLast5Min)}`),
      mkParam('Запись (текущая / 5 мин)', `${fmtBytes(row.writeCurrent)} / ${fmtBytes(row.writeLast5Min)}`),
      mkParam('Вызовов (всего / 5 мин)', `${fmtNum(row.callsAll)} / ${fmtNum(row.callsLast5Min)}`),
      mkParam('Данных СУБД (всего / 5 мин)', `${fmtBytes(row.dbmsBytesAll)} / ${fmtBytes(row.dbmsBytesLast5Min)}`)
    )
  );

  const container = el('div', { class: 'diag-container' },
    hero,
    stateSection,
    issuesSection,
    jrSection,
    resSection
  );

  const refreshAfter = () => {
    $('#btnRefresh')?.click();
  };

  const modalButtons = [
    { text: 'Все поля (RAW)', cls: '', onClick: () => { grid?.showRawDetails(row); return true; } },
    { text: 'Блокировки сеанса', cls: '', onClick: () => {
      if (serverKey && clusterId && row.infobaseId) {
        showSessionLocks(serverKey, clusterId, row, lookup || createLookup(serverKey, clusterId));
      } else {
        toast('Не удалось определить параметры кластера или базы', 'warn');
      }
      return true;
    }}
  ];

  if (canOn({ serverKey, clusterId }, 'Operator')) {
    modalButtons.push({
      text: 'Прервать вызов',
      cls: 'btn-warn operator-only',
      onClick: async () => {
        if (serverKey && clusterId) {
          await interruptSessions({ serverKey, clusterId }, [row], refreshAfter);
        }
        return true;
      }
    });
    modalButtons.push({
      text: 'Завершить сеанс…',
      cls: 'btn-danger operator-only',
      onClick: async () => {
        if (serverKey && clusterId) {
          await terminateSessions({ serverKey, clusterId }, [row], refreshAfter);
        }
        return true;
      }
    });
  }

  modalButtons.push({ text: 'Закрыть', cls: 'btn-accent', default: true });

  openModal({
    title: `Диагностика сеанса № ${row.number || '—'} · ${row.userName || (isJob ? 'Фоновое задание' : 'DefUser')}`,
    wide: true,
    body: [container],
    buttons: modalButtons
  });
}

const processColumns = [
  { key: 'host', title: 'Компьютер' },
  { key: 'port', title: 'Порт', num: true, fmt: v => String(v) },
  { key: 'pid', title: 'PID' },
  { key: 'use', title: 'Использование', fmt: v => USE_NAMES[v] ?? String(v) },
  { key: 'enable', title: 'Включён', fmt: fmtBool },
  { key: 'running', title: 'Активен', fmt: v => fmtBool(v === 1) },
  { key: 'memorySize', title: 'Память', num: true, fmt: v => fmtBytes(v * 1024) },
  { key: 'memoryExcessTime', title: 'Память превышена, с', num: true },
  { key: 'availablePerformance', title: 'Доступная производительность', num: true },
  { key: 'startedAt', title: 'Время запуска', fmt: fmtDate },
  { key: 'connections', title: 'Соединений', num: true },
  { key: 'avgCallTime', title: 'Реакция сервера, с', num: true, fmt: v => fmtFixed(v) },
  { key: 'avgServerCallTime', title: 'Затрачено сервером, с', num: true, fmt: v => fmtFixed(v) },
  { key: 'avgDbCallTime', title: 'Затрачено СУБД, с', num: true, fmt: v => fmtFixed(v) },
  { key: 'avgBackCallTime', title: 'Затрачено клиентом, с', num: true, fmt: v => fmtFixed(v) },
  { key: 'avgLockCallTime', title: 'Затрачено менеджером блокировок, с', num: true, fmt: v => fmtFixed(v) },
  { key: 'avgThreads', title: 'Клиентских потоков', num: true, fmt: v => fmtFixed(v, 2) },
  { key: 'capacity', title: 'Производительность', num: true, hidden: true },
  { key: 'selectionSize', title: 'Выборка', num: true, hidden: true },
  { key: 'reserve', title: 'Резервный', fmt: fmtBool, hidden: true },
  { key: 'license', title: 'Лицензия', get: r => r.licenses?.[0]?.shortPresentation || '' },
  { key: 'id', title: 'UUID', hidden: true },
];

const workingServerColumns = [
  { key: 'name', title: 'Описание' },
  { key: 'agentHost', title: 'Компьютер' },
  { key: 'agentPort', title: 'IP порт', num: true, fmt: v => String(v) },
  { key: 'portRanges', title: 'Диапазоны IP портов', get: r => (r.portRanges || []).map(p => `${p.low}:${p.high}`).join(', ') },
  { key: 'mainServer', title: 'Центральный сервер', fmt: fmtBool },
  { key: 'clusterPort', title: 'Порт главного менеджера', num: true, fmt: v => String(v) },
  { key: 'memoryLimit', title: 'Макс. объём памяти РП', num: true, fmt: fmtBytes },
  { key: 'safeCallMemoryLimit', title: 'Безопасный расход памяти за вызов', num: true, fmt: fmtBytes },
  { key: 'safeWorkingProcessesMemoryLimit', title: 'Память, до которой сервер производителен', num: true, fmt: fmtBytes },
  { key: 'criticalTotalMemory', title: 'Критический объём памяти', num: true, fmt: fmtBytes },
  { key: 'temporaryAllowedTotalMemory', title: 'Временно допустимый объём памяти', num: true, fmt: fmtBytes },
  { key: 'temporaryAllowedTotalMemoryTimeLimit', title: 'Интервал превышения, с', num: true },
  { key: 'infobasesLimit', title: 'ИБ на процесс', num: true },
  { key: 'connectionsLimit', title: 'Соединений на процесс', num: true },
  { key: 'dedicateManagers', title: 'Менеджер под каждый сервис', fmt: fmtBool },
  { key: 'id', title: 'UUID', hidden: true },
];

const managerColumns = [
  { key: 'description', title: 'Описание' },
  { key: 'host', title: 'Компьютер' },
  { key: 'port', title: 'Порт', num: true, fmt: v => String(v) },
  { key: 'pid', title: 'PID' },
  { key: 'mainManager', title: 'Главный', fmt: v => fmtBool(v === 1) },
  { key: 'id', title: 'UUID', hidden: true },
];

function serviceColumns(lookup) {
  return [
    { key: 'name', title: 'Имя' },
    { key: 'description', title: 'Описание' },
    { key: 'mainOnly', title: 'Только на главном', fmt: v => fmtBool(v === 1) },
    { key: 'managers', title: 'Менеджеры', get: r => (r.managers || []).map(m => lookup.managerName(m)).join(', ') },
  ];
}

const licenseColumns = [
  { key: 'kind', title: 'Вид' },
  { key: 'presentation', title: 'Лицензия' },
  { key: 'count', title: 'Занято', num: true },
];

const adminColumns = [
  { key: 'name', title: 'Имя' },
  { key: 'description', title: 'Описание' },
  { key: 'passwordAuthAllowed', title: 'Вход по паролю', fmt: fmtBool },
  { key: 'sysAuthAllowed', title: 'Аутентификация ОС', fmt: fmtBool },
  { key: 'sysUserName', title: 'Пользователь ОС' },
];

const RULE_TYPES = { Auto: 'Авто', Always: 'Назначать', Never: 'Не назначать' };

const assignmentRuleColumns = [
  { key: 'workingServerName', title: 'Рабочий сервер' },
  { key: 'position', title: '№ в списке', num: true, fmt: v => String(v + 1) },
  { key: 'objectType', title: 'Тип объекта', get: r => r.rule.objectType, fmt: v => v || 'Любой' },
  { key: 'infobaseName', title: 'Имя ИБ', get: r => r.rule.infobaseName },
  { key: 'ruleType', title: 'Тип требования', get: r => r.rule.ruleType, fmt: v => RULE_TYPES[v] || v },
  { key: 'applicationExt', title: 'Значение доп. параметра', get: r => r.rule.applicationExt },
  { key: 'priority', title: 'Приоритет', num: true, get: r => r.rule.priority },
  { key: 'id', title: 'UUID', get: r => r.rule.id, hidden: true },
];

const PROFILE_FLAGS = [
  ['safeModeProfile', 'Может использоваться как профиль безопасного режима'],
  ['fullPrivilegedMode', 'Полный доступ к привилегированному режиму'],
  ['fileSystemFullAccess', 'Полный доступ к файловой системе'],
  ['comFullAccess', 'Полный доступ к COM-объектам'],
  ['addInFullAccess', 'Полный доступ к внешним компонентам'],
  ['unsafeExternalModuleFullAccess', 'Полный доступ к внешним модулям'],
  ['externalAppFullAccess', 'Полный доступ к приложениям ОС'],
  ['internetFullAccess', 'Полный доступ к интернет-ресурсам'],
  ['cryptographyAllowed', 'Разрешена криптография'],
  ['rightExtension', 'Расширение прав разрешено'],
  ['allModulesExtension', 'Расширение всех модулей'],
];

const PROFILE_TEXTS = [
  ['rightExtensionDefinitionRoles', 'Роли, определяющие расширение прав'],
  ['modulesAvailableForExtension', 'Модули, доступные для расширения'],
  ['modulesNotAvailableForExtension', 'Модули, недоступные для расширения'],
  ['privilegedModeRoles', 'Роли привилегированного режима (платформа 8.3.23+)'],
];

const securityProfileColumns = [
  { key: 'name', title: 'Имя' },
  { key: 'description', title: 'Описание' },
  ...PROFILE_FLAGS.map(([key, title]) => ({ key, title, fmt: fmtBool, hidden: !['safeModeProfile', 'fullPrivilegedMode', 'fileSystemFullAccess'].includes(key) })),
  ...PROFILE_TEXTS.map(([key, title]) => ({ key, title, hidden: true })),
];

const SERVICE_STATES = { Running: 'Работает', Stopped: 'Остановлена', 'Start Pending': 'Запускается', 'Stop Pending': 'Останавливается', Paused: 'Приостановлена' };
/** Работает — мятный, остановлена — красный, переходные состояния — янтарь. */
const serviceStateTone = state => (state === 'Running' ? 'ok' : state === 'Stopped' ? 'error' : 'warn');

const infobaseColumns = [
  { key: 'name', title: 'Имя', main: true },
  { key: 'description', title: 'Описание' },
  {
    key: 'sessionsDeny',
    title: 'Сеансы',
    fmt: (v, r) => (r.sessionsDeny === true ? 'Заблокированы' : r.sessionsDeny === false ? 'Разрешены' : '—'),
    badge: r => (r.sessionsDeny === true ? 'error' : r.sessionsDeny === false ? 'ok' : 'muted'),
  },
  {
    key: 'scheduledJobsDeny',
    title: 'Регламентные',
    fmt: (v, r) => (r.scheduledJobsDeny === true ? 'Запрещены' : r.scheduledJobsDeny === false ? 'Разрешены' : '—'),
    badge: r => (r.scheduledJobsDeny === true ? 'warn' : r.scheduledJobsDeny === false ? 'ok' : 'muted'),
  },
  {
    key: 'dbServer',
    title: 'Сервер СУБД',
    render: (r, v) => {
      const host = r.dbServerHost || v || '';
      if (!host) return '—';
      return el('span', { title: r.dbServer && r.dbServer !== host ? `Исходный адрес в 1С: ${r.dbServer}` : '' }, host);
    }
  },
  { key: 'dbName', title: 'База СУБД', fmt: v => v || '—' },
  {
    key: 'dbmsStatus',
    title: 'Статус на СУБД',
    render: (r) => {
      const cKey = state.selected?.type === 'cluster' ? cacheKey(state.selected.serverKey, state.selected.clusterId) : null;
      const checks = cKey ? state.dbmsChecks?.get(cKey) : null;
      const check = checks ? checks[r.id] : null;
      if (!check) return el('span', { class: 'text-faint' }, '—');
      if (check.exists) {
        return el('span', { class: 'badge badge-ok', title: `База найдена на сервере СУБД. Состояние: ${check.state || 'ONLINE'}` }, icon('check'), 'Есть на СУБД');
      }
      if (check.state === 'NOT_FOUND') {
        return el('span', { class: 'badge badge-error badge-pill', title: check.error || 'База физически отсутствует на сервере СУБД!' }, icon('warning'), 'Нет на СУБД');
      }
      return el('span', { class: 'badge badge-warn', title: check.error || check.state }, 'Недоступно');
    }
  },
  { key: 'id', title: 'UUID', hidden: true },
];

// ---------- Справочники кластера (имена баз, процессов, менеджеров) ----------

function createLookup(serverKey, clusterId, silent = false, signal) {
  const base = clusterUrl(serverKey, clusterId);
  const ctx = silent ? null : { serverKey, clusterId };
  const lookup = {
    serverKey,
    infobases: new Map(),
    processes: new Map(),
    sessions: new Map(),
    managers: new Map(),
    infobaseName: id => lookup.infobases.get(id)?.name || '',
    processName: id => {
      const p = lookup.processes.get(id);
      return p ? `${p.host}:${p.port} (${p.pid})` : '';
    },
    session: id => lookup.sessions.get(id),
    managerName: id => {
      const m = lookup.managers.get(id);
      return m ? `${m.host}:${m.port}` : id;
    },
    async loadInfobases() {
      const list = await api('GET', base + '/infobases' + (silent ? '?summariesOnly=true' : ''), undefined, ctx, signal);
      if (!silent) state.infobases.set(cacheKey(serverKey, clusterId), list);
      lookup.infobases = new Map(list.map(i => [i.id, i]));
      return list;
    },
    async loadProcesses() {
      const list = await api('GET', `${base}/processes`, undefined, ctx, signal);
      lookup.processes = new Map(list.map(p => [p.id, p]));
      return list;
    },
    async loadSessions(infobaseId) {
      const query = infobaseId ? `?infobaseId=${infobaseId}` : '';
      const list = await api('GET', `${base}/sessions${query}`, undefined, ctx, signal);
      lookup.sessions = new Map(list.map(s => [s.id, s]));
      return list;
    },
    async loadManagers() {
      const list = await api('GET', `${base}/managers`, undefined, ctx, signal);
      lookup.managers = new Map(list.map(m => [m.id, m]));
      return list;
    },
  };
  const cached = state.infobases.get(cacheKey(serverKey, clusterId));
  if (cached) lookup.infobases = new Map(cached.map(i => [i.id, i]));
  if (!silent) state.activeLookup = lookup;
  return lookup;
}

// ---------- Разделы кластера ----------

const SECTIONS = [
  ['sessions', 'Сеансы'],
  ['connections', 'Соединения'],
  ['locks', 'Блокировки'],
  ['problems', 'Потенциальные проблемы'],
  ['processes', 'Рабочие процессы'],
  ['working-servers', 'Рабочие серверы'],
  ['managers', 'Менеджеры кластера'],
  ['services', 'Сервисы кластера'],
  ['assignment-rules', 'Требования назначения'],
  ['security-profiles', 'Профили безопасности'],
  ['licenses', 'Лицензии'],
  ['admins', 'Администраторы'],
];
/** Разделы на виду (вкладки и дерево); остальные — в меню «Ещё ▾» на странице кластера. */
const PRIMARY_SECTIONS = new Set(['sessions', 'connections', 'locks', 'problems', 'processes']);
const SECTION_ICONS = { sessions: 'users', connections: 'link', locks: 'lock', problems: 'warning', processes: 'cpu', infobases: 'database' };

// ---------- Обзор: сводные таблицы по всем серверам ----------

const DISCOVERY_STATUS = { Ok: 'OK', Warning: 'Внимание', Error: 'Ошибка' };

function saveTreeState() {
  storage.set('tree:selected', state.selected);
  storage.set('home:view', state.view);
  syncHash();
}

// ---------- Адрес страницы (URL Deep Linking) ----------
// Короткие, человекопонятные ссылки без экранирования двоеточия и без лишних UUID:
//   #/clusters | #/infobases | #/keys | #/repositories | #/registry
//   #/server/{сервер}
//   #/cluster/{сервер}/{раздел}            (если кластер один на сервере)
//   #/cluster/{сервер}/{кластер}/{раздел}  (по имени или алиасу кластера)
//   #/ib/{сервер}/{имя-базы}
//   #/ib/{сервер}/{кластер}/{имя-базы}
//   #/ib/{имя-базы}                        (глобальный поиск по имени базы)
// Также полностью поддерживаются легаси-ссылки:
//   #/server/{сервер}/cluster/{кластер}/infobase/{база}

const HOME_VIEWS = ['clusters', 'infobases', 'keys', 'repositories', 'registry', 'problems', 'audit'];
const CLUSTER_SECTIONS = new Set(['sessions', 'connections', 'locks', 'problems', 'processes', 'infobases', 'working-servers', 'managers', 'services', 'assignment-rules', 'security-profiles', 'licenses', 'admins']);

function cleanServerKey(serverKey) {
  return String(serverKey || '').trim();
}

function getRoutePath() {
  if (location.hash && location.hash !== '#' && location.hash !== '#/') {
    return location.hash.replace(/^#\/?/, '').trim();
  }
  const path = (location.pathname || '').replace(/^\//, '').trim();
  if (path && path !== 'index.html' && path !== 'default.html') {
    return path;
  }
  return '';
}

function selectionToHash(selection, view) {
  if (!selection) return `#/${view || 'clusters'}`;
  const srv = cleanServerKey(selection.serverKey);

  if (selection.type === 'server') {
    return `#/server/${srv}`;
  }

  if (selection.type === 'cluster') {
    const cluster = findCluster(selection.serverKey, selection.clusterId);
    const serverNode = findServer(selection.serverKey);
    const section = selection.section || 'sessions';
    if (serverNode && (!serverNode.clusters || serverNode.clusters.length <= 1)) {
      return `#/cluster/${srv}/${section}`;
    }
    const slug = cluster ? (cluster.alias || cluster.name || cluster.id) : (selection.clusterId || 'main');
    return `#/cluster/${srv}/${encodeURIComponent(slug)}/${section}`;
  }

  if (selection.type === 'infobase') {
    let name = selection.infobaseName;
    if (!name) {
      const list = state.infobases.get(cacheKey(selection.serverKey, selection.clusterId));
      const found = list?.find(ib => ib.id === selection.infobaseId);
      if (found) name = found.name;
    }
    const target = name ? encodeURIComponent(name) : (selection.infobaseId || '');
    return `#/ib/${srv}/${target}`;
  }

  return `#/${view || 'clusters'}`;
}

/** Разбор адреса: {view} для обзора, {selection} для объекта, null — адрес не наш. */
function hashToRoute(hash) {
  let raw = String(hash || '').replace(/^#\/?/, '').trim();
  if (!raw) return null;
  raw = raw.split('?')[0].split('&')[0].trim();
  if (!raw) return null;
  const parts = raw.split('/').filter(Boolean).map(p => {
    try { return decodeURIComponent(p); } catch { return p; }
  });
  if (!parts.length) return null;

  // 1. Домашние разделы обзора
  if (parts.length === 1 && HOME_VIEWS.includes(parts[0])) {
    return { view: parts[0], selection: null };
  }

  // 2. Короткие ссылки на базу: #/ib/...
  if (parts[0] === 'ib') {
    if (parts.length === 2) {
      return { selection: { type: 'infobase', rawInfobase: parts[1], infobaseName: parts[1] } };
    }
    if (parts.length === 3) {
      return { selection: { type: 'infobase', serverKey: parts[1], rawInfobase: parts[2], infobaseName: parts[2] } };
    }
    if (parts.length >= 4) {
      return { selection: { type: 'infobase', serverKey: parts[1], clusterId: parts[2], rawInfobase: parts[3], infobaseName: parts[3] } };
    }
  }

  // 3. Короткие ссылки на кластер: #/cluster/{сервер}/...
  if (parts[0] === 'cluster' && parts[1]) {
    const serverKey = parts[1];
    if (parts.length === 2) {
      return { selection: { type: 'cluster', serverKey, section: 'sessions' } };
    }
    if (parts.length === 3) {
      if (CLUSTER_SECTIONS.has(parts[2])) {
        return { selection: { type: 'cluster', serverKey, section: parts[2] } };
      }
      return { selection: { type: 'cluster', serverKey, clusterId: parts[2], section: 'sessions' } };
    }
    return { selection: { type: 'cluster', serverKey, clusterId: parts[2], section: parts[3] || 'sessions' } };
  }

  // 4. Сервер и легаси-ссылки: #/server/{сервер}/...
  if (parts[0] === 'server' && parts[1]) {
    const serverKey = parts[1];
    if (parts.length === 2) {
      return { selection: { type: 'server', serverKey } };
    }
    if (parts[2] === 'cluster' && parts[3]) {
      const clusterId = parts[3];
      if (parts[4] === 'infobase' && parts[5]) {
        return { selection: { type: 'infobase', serverKey, clusterId, infobaseId: parts[5], rawInfobase: parts[5] } };
      }
      return { selection: { type: 'cluster', serverKey, clusterId, section: parts[4] || 'sessions' } };
    }
    return { selection: { type: 'server', serverKey } };
  }

  return null;
}

/** Разрешить имена/алиасы объектов из URL в реальные серверы, GUID кластеров и баз. */
async function resolveSelection(s) {
  if (!s) return null;

  // 1. Поиск базы без сервера (#/ib/{база})
  if (s.type === 'infobase' && !s.serverKey && (s.infobaseName || s.rawInfobase)) {
    const target = (s.infobaseName || s.rawInfobase).toLowerCase();
    let found = null;
    for (const [key, rows] of state.infobases) {
      const match = (rows || []).find(r => r.name?.toLowerCase() === target || r.id?.toLowerCase() === target);
      if (match) {
        const [srv, cl] = key.split('|');
        found = { serverKey: srv, clusterId: cl, infobaseId: match.id, infobaseName: match.name };
        break;
      }
    }
    if (!found) {
      await loadAllInfobases();
      for (const [key, rows] of state.infobases) {
        const match = (rows || []).find(r => r.name?.toLowerCase() === target || r.id?.toLowerCase() === target);
        if (match) {
          const [srv, cl] = key.split('|');
          found = { serverKey: srv, clusterId: cl, infobaseId: match.id, infobaseName: match.name };
          break;
        }
      }
    }
    if (found) {
      Object.assign(s, found);
      syncHash(true);
    }
  }

  // 2. Поиск сервера
  const serverNode = findServer(s.serverKey);
  if (!serverNode) return s;
  const originalServerKey = s.serverKey;
  s.serverKey = serverNode.server.key;

  // 3. Поиск кластера
  if (s.type === 'cluster' || s.type === 'infobase') {
    let cluster = null;
    if (s.clusterId && s.clusterId !== 'main') {
      cluster = findCluster(s.serverKey, s.clusterId);
    }
    if (!cluster && originalServerKey) {
      const parts = originalServerKey.split(':');
      const port = parseInt(parts[1], 10) || 0;
      if (port && port !== 1545) {
        cluster = (serverNode.clusters || []).find(c => c.port === port);
      }
    }
    if (!cluster && serverNode.clusters?.length) {
      cluster = serverNode.clusters[0];
    }
    if (cluster) {
      s.clusterId = cluster.id;
    }
  }

  // 4. Поиск базы на данном сервере
  if (s.type === 'infobase' && !s.infobaseId && (s.infobaseName || s.rawInfobase)) {
    const target = (s.infobaseName || s.rawInfobase).toLowerCase();
    const clusters = s.clusterId
      ? [findCluster(s.serverKey, s.clusterId)].filter(Boolean)
      : (serverNode.clusters || []);

    for (const cl of clusters) {
      let rows = state.infobases.get(cacheKey(s.serverKey, cl.id));
      if (!rows) {
        try {
          rows = await api('GET', `${clusterUrl(s.serverKey, cl.id)}/infobases`);
          state.infobases.set(cacheKey(s.serverKey, cl.id), rows);
        } catch {
          rows = [];
        }
      }
      const match = (rows || []).find(r => r.name?.toLowerCase() === target || r.id?.toLowerCase() === target);
      if (match) {
        s.clusterId = cl.id;
        s.infobaseId = match.id;
        s.infobaseName = match.name;
        break;
      }
    }
  }

  return s;
}

function syncHash(replace = false) {
  const hash = selectionToHash(state.selected, state.view);
  if (location.hash !== hash) {
    if (replace) history.replaceState(null, '', hash);
    else history.pushState(null, '', hash);
  }
}

/** Применить адрес к состоянию; true — адрес распознан. */
function applyRoute(route) {
  if (!route) return false;
  if (route.view) state.view = route.view;
  state.selected = route.selection;
  storage.set('tree:selected', state.selected);
  storage.set('home:view', state.view);
  return true;
}

window.addEventListener('popstate', async () => {
  if (!applyRoute(hashToRoute(getRoutePath()))) return;
  closeAllOverlays();
  renderOverview();
  await showSelection();
});

window.addEventListener('hashchange', async () => {
  if (!applyRoute(hashToRoute(getRoutePath()))) return;
  closeAllOverlays();
  renderOverview();
  await showSelection();
});

/** Закрыть меню, поповеры и палитру (окна с вводом данных не трогаем). */
function closeAllOverlays() {
  hideContextMenu();
  document.querySelectorAll('.popover').forEach(p => p.remove());
  closePalette();
}

const envOf = node => (node.server.group || '').trim();
/** PROD оформляется фирменным золотистым акцентом, чтобы не создавать ложного ощущения аварии. */
const envTone = env => {
  const name = String(env || '').toUpperCase();
  if (name.startsWith('PROD')) return 'prod';
  if (name.startsWith('TEST') || name.startsWith('PREPROD') || name.startsWith('STAGE')) return 'warn';
  if (name.startsWith('DEV')) return 'dev';
  return name ? 'info' : '';
};
/** Среда в таблице: аккуратный четкий индикатор (микро-пилл с мягким фоном и точкой). */
const envBadge = text => {
  if (!text) return '';
  const tone = envTone(text);
  return el('span', { class: `env-badge env-${tone}` }, text);
};
const envMatches = node => state.env === 'ALL' || envOf(node).toUpperCase() === state.env;
/** Выполняет worker для элементов не более чем в limit потоков. */
async function runLimited(items, limit, worker) {
  let next = 0;
  const runners = Array.from({ length: Math.min(limit, items.length) }, async () => {
    while (next < items.length) {
      const item = items[next++];
      await worker(item);
    }
  });
  await Promise.all(runners);
}

function allClusters() {
  return state.tree.flatMap(node => node.clusters.map(cluster => ({ node, cluster, key: cacheKey(node.server.key, cluster.id) })));
}

/** Один сервер на хост: службы Windows у серверов RAS одного компьютера общие. */
function clusterRows() {
  const rows = [];
  const filter = storage.get('home-clusters:filter', 'all');
  for (const node of state.tree.filter(envMatches)) {
    const base = { node, env: envOf(node), server: serverTitle(node), serverKey: node.server.key, agentVersion: node.agentVersion || '', discovered: !!node.server.discovered };
    if (node.error || !node.clusters.length) {
      if (filter === 'hasBases') continue;
      if (filter === 'empty' && node.error) continue;
      if (filter === 'ghostBases') continue;
      if (filter === 'errors' && !node.error) continue;
      rows.push({ ...base, key: `s:${node.server.key}`, cluster: null, name: '', address: '', infobases: null, hasSavedCredentials: false,
        stateText: node.error || 'Кластеров нет', level: node.error ? 'error' : 'muted' });
      continue;
    }
    for (const cluster of node.clusters) {
      const key = cacheKey(node.server.key, cluster.id);
      const list = state.infobases.get(key);
      const ibError = state.infobaseErrors.get(key);
      const count = list ? list.length : (node.error ? null : (state.infobases.has(key) ? 0 : null));
      const isEmpty = count === 0;
      const isError = Boolean(ibError || node.error);
      const dbmsChecks = state.dbmsChecks?.get(key);
      const hasGhostBases = dbmsChecks ? Object.values(dbmsChecks).some(c => !c.exists && c.state === 'NOT_FOUND') : false;

      if (filter === 'empty' && !isEmpty) continue;
      if (filter === 'hasBases' && (isEmpty || count === null)) continue;
      if (filter === 'ghostBases' && !hasGhostBases) continue;
      if (filter === 'errors' && !isError) continue;

      let stateText = ibError ? `Список баз недоступен: ${ibError}` : 'Доступен';
      let level = ibError ? 'warn' : 'ok';
      if (hasGhostBases) {
        stateText = 'Есть базы, отсутствующие на СУБД';
        level = 'warn';
      } else if (isEmpty) {
        stateText = 'Пустой кластер (0 баз)';
        level = 'muted';
      }

      rows.push({ ...base, key: `c:${key}`, cluster, name: cluster.name, alias: cluster.alias || '', address: `${cluster.host}:${cluster.port}`,
        infobases: count, hasSavedCredentials: cluster.hasSavedCredentials, hasGhostBases,
        stateText, level });
    }
  }
  return rows;
}

function infobaseRows() {
  const rows = [];
  const lockFilter = storage.get('home-infobases:lockFilter', 'all');
  for (const { node, cluster, key } of allClusters()) {
    if (!envMatches(node)) continue;
    for (const ib of state.infobases.get(key) || []) {
      if (lockFilter === 'blockedSessions' && ib.sessionsDeny !== true) continue;
      if (lockFilter === 'blockedJobs' && ib.scheduledJobsDeny !== true) continue;
      if (lockFilter === 'anyLock' && ib.sessionsDeny !== true && ib.scheduledJobsDeny !== true) continue;
      rows.push({
        key: `${key}|${ib.id}`,
        env: envOf(node),
        name: ib.name,
        description: ib.description,
        sessionsDeny: ib.sessionsDeny,
        scheduledJobsDeny: ib.scheduledJobsDeny,
        cluster: cluster.alias ? `${cluster.alias} (${cluster.name})` : cluster.name,
        clusterAlias: cluster.alias || '',
        clusterRawName: cluster.name,
        address: `${cluster.host}:${cluster.port}`,
        server: serverTitle(node),
        serverKey: node.server.key,
        clusterId: cluster.id,
        id: ib.id,
      });
    }
  }
  return rows;
}

async function loadAllInfobases(force = false) {
  // Ручное обновление во время фоновой загрузки: дождаться её и перезагрузить заново.
  while (state.infobasesLoading) {
    const current = state.infobasesLoading;
    await current.catch(() => {});
    if (!force) return;
  }
  const targets = allClusters().filter(x => force || (!state.infobases.has(x.key) && !state.infobaseErrors.has(x.key)));
  if (!targets.length) return Promise.resolve();
  state.infobasesLoading = runLimited(targets, 6, async ({ node, cluster, key }) => {
    const isCurrent = () => allClusters().some(x => x.key === key); // кластер мог пропасть после обновления списка
    try {
      const rows = await api('GET', `${clusterUrl(node.server.key, cluster.id)}/infobases`);
      if (!isCurrent()) return;
      state.infobases.set(key, rows);
      state.infobaseErrors.delete(key);
    } catch (e) {
      if (isCurrent()) state.infobaseErrors.set(key, e.message);
    }
  }).finally(() => {
    state.infobasesLoading = null;
    renderOverview();
  });
  renderOverview();
  return state.infobasesLoading;
}

function openClusterRow(row) {
  if (row.cluster) select({ type: 'cluster', serverKey: row.serverKey, clusterId: row.cluster.id });
  else select({ type: 'server', serverKey: row.serverKey });
}

function envSelect() {
  const box = el('select', { class: 'env-select', title: 'Среда — группа сервера в реестре' });
  box.addEventListener('change', () => {
    state.env = box.value;
    storage.set('home:env', state.env);
    renderOverview();
  });
  return box;
}

function fillEnvSelect(box) {
  const groups = [...new Set(state.tree.map(n => envOf(n).toUpperCase()).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'ru'));
  if (state.env !== 'ALL' && !groups.includes(state.env)) groups.push(state.env);
  box.replaceChildren(el('option', { value: 'ALL' }, 'Все среды'), ...groups.map(g => el('option', { value: g }, g)));
  box.value = state.env;
}

function lockSelect(storageKey, onFilterChanged) {
  const box = el('select', { class: 'lock-select', title: 'Фильтр по блокировкам сеансов и регламентных заданий' },
    el('option', { value: 'all' }, 'Все базы'),
    el('option', { value: 'blockedSessions' }, 'Сеансы заблокированы'),
    el('option', { value: 'blockedJobs' }, 'Регламентные запрещены'),
    el('option', { value: 'anyLock' }, 'Любая блокировка'),
  );
  box.value = storage.get(storageKey, 'all');
  box.addEventListener('change', () => {
    storage.set(storageKey, box.value);
    onFilterChanged();
  });
  return box;
}

function clusterStateFilters(storageKey, onFilterChanged) {
  const current = storage.get(storageKey, 'all');
  const container = el('div', { class: 'filter-segmented cluster-state-segmented', title: 'Быстрый фильтр по состоянию кластеров' });

  const items = [
    { id: 'all', title: 'Все' },
    { id: 'hasBases', title: 'С базами' },
    { id: 'empty', title: 'Пустые' },
    { id: 'ghostBases', title: 'Нет на СУБД' },
    { id: 'errors', title: 'Ошибки' },
  ];

  for (const item of items) {
    const btn = el('button', {
      type: 'button',
      class: `filter-seg-btn ${current === item.id ? 'active' : ''}`,
      'data-filter': item.id,
      title: item.title,
      onclick: () => {
        storage.set(storageKey, item.id);
        container.querySelectorAll('.filter-seg-btn').forEach(b => b.classList.toggle('active', b.dataset.filter === item.id));
        onFilterChanged();
      }
    },
      el('span', { class: 'filter-seg-title' }, item.title),
      el('span', { class: 'filter-seg-count', 'data-count-for': item.id }, '')
    );
    container.append(btn);
  }
  return container;
}

function updateClusterFilterCounts(root) {
  if (!root) return;
  let total = 0, hasBases = 0, empty = 0, ghostBases = 0, errors = 0;
  for (const node of state.tree.filter(envMatches)) {
    if (node.error || !node.clusters.length) {
      if (node.error) errors++;
      continue;
    }
    for (const cluster of node.clusters) {
      total++;
      const key = cacheKey(node.server.key, cluster.id);
      const list = state.infobases.get(key);
      const ibError = state.infobaseErrors.get(key);
      const count = list ? list.length : (node.error ? null : (state.infobases.has(key) ? 0 : null));
      const isEmpty = count === 0;
      const dbmsChecks = state.dbmsChecks?.get(key);
      const hasGhost = dbmsChecks ? Object.values(dbmsChecks).some(c => !c.exists && c.state === 'NOT_FOUND') : false;
      if (hasGhost) ghostBases++;
      if (isEmpty) empty++;
      if (count > 0) hasBases++;
      if (ibError) errors++;
    }
  }
  const set = (id, count) => {
    const elCount = root.querySelector(`[data-count-for="${id}"]`);
    if (elCount) {
      elCount.textContent = count > 0 ? String(count) : (id === 'all' && total > 0 ? String(total) : '');
    }
  };
  set('all', total);
  set('hasBases', hasBases);
  set('empty', empty);
  set('ghostBases', ghostBases);
  set('errors', errors);
}

function homeToolbar() {
  return [
    state.me.isSuperAdmin ? el('button', { class: 'btn', title: 'Найти серверы RAS на хостах из Console:Discovery:Servers', onclick: runDiscovery }, icon('radar'), 'Обнаружить серверы') : null,
  ];
}

/** Обновление таблицы обзора: кнопка «Обновить» в шапке, клавиша R и автообновление. */
const HOME_REFRESH = {
  clusters: async () => { await loadTree(); await loadAllInfobases(true); },
  infobases: () => loadAllInfobases(true),
  keys: () => loadKeys(true),
  repositories: () => loadRepositories(true),
  registry: async () => { await loadTree(); await loadRegistry(); },
};

function levelClass(row) {
  return { ok: 'cell-ok', warn: 'cell-warn', error: 'cell-error', muted: 'cell-muted' }[row.level] || '';
}

function createHomeGrid(view) {
  if (view === 'clusters') {
    return new DataGrid({
      id: 'home-clusters',
      rowKey: r => r.key,
      title: r => (r.cluster ? `Кластер ${r.name}` : `Сервер ${r.server}`),
      filters: [envSelect(), clusterStateFilters('home-clusters:filter', () => renderHome())],
      columns: [
        { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
        { key: 'server', title: 'Сервер RAS' },
        { key: 'serverKey', title: 'Адрес RAS' },
        { key: 'name', title: 'Кластер', main: true, render: (r, text) => r.cluster?.alias ? el('span', {}, el('b', {}, r.cluster.alias), el('span', { class: 'text-faint', style: 'margin-left: 6px; font-size: 11px;' }, `(${text})`)) : text },
        { key: 'alias', title: 'Второе имя (алиас)', get: r => r.cluster?.alias || '', hidden: true },
        { key: 'address', title: 'Агент' },
        { key: 'agentVersion', title: 'Версия агента' },
        {
          key: 'infobases',
          title: 'Баз',
          num: true,
          render: (r, v) => {
            if (v === null || v === undefined) return '';
            if (v === 0) {
              return el('span', {
                class: 'badge badge-warn badge-pill',
                title: 'Пустой кластер (0 баз). Щелчок — удалить кластер.',
                onclick: (e) => {
                  e.stopPropagation();
                  if (state.me.isSuperAdmin && r.cluster) confirmDeleteCluster(r.serverKey, r.cluster, 0);
                }
              }, icon('warning'), '0 (пустой)');
            }
            if (r.hasGhostBases) {
              return el('span', {},
                String(v),
                el('span', { class: 'badge badge-error badge-pill', style: 'margin-left: 6px;', title: 'В кластере есть базы, отсутствующие на сервере СУБД!' }, icon('warning'), 'Призраки')
              );
            }
            return String(v);
          }
        },
        { key: 'hasSavedCredentials', title: 'Учётные данные', fmt: v => (v ? 'Сохранены' : '') },
        { key: 'stateText', title: 'Состояние', cls: levelClass },
        { key: 'discovered', title: 'Найден обнаружением', fmt: fmtBool, hidden: true },
        { key: 'clusterId', title: 'UUID кластера', get: r => r.cluster?.id || '', hidden: true },
      ],
      onOpen: openClusterRow,
      contextItems: rows => {
        const r = rows[0];
        const section = key => select({ type: 'cluster', serverKey: r.serverKey, clusterId: r.cluster.id, section: key });
        return [
          { text: 'Открыть кластер', hidden: !r.cluster, action: () => openClusterRow(r) },
          { text: 'Информационные базы', hidden: !r.cluster, action: () => section('infobases') },
          { text: 'Сеансы', hidden: !r.cluster, action: () => section('sessions') },
          ...SECTIONS.filter(([key]) => key !== 'sessions').map(([key, title]) => ({ text: title, hidden: !r.cluster, action: () => section(key) })),
          { text: 'Сервер RAS и службы', action: () => select({ type: 'server', serverKey: r.serverKey }) },
          { text: 'Изменить сервер…', hidden: !state.me.isSuperAdmin, action: () => editServerEntry(r.node.server) },
          '-',
          { text: 'Удалить кластер…', danger: true, hidden: !r.cluster || !state.me.isSuperAdmin, action: () => confirmDeleteCluster(r.serverKey, r.cluster, r.infobases) },
        ];
      },
      toolbar: homeToolbar(),
    });
  }
  if (view === 'registry') {
    return new DataGrid({
      id: 'registry',
      rowKey: r => r.key,
      title: r => `Сервер ${r.key}`,
      selectable: true,
      filters: [envSelect()],
      columns: [
        { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
        { key: 'key', title: 'Адрес RAS' },
        { key: 'description', title: 'Описание' },
        { key: 'source', title: 'Источник' },
        { key: 'agentVersion', title: 'Версия агента' },
        { key: 'clusters', title: 'Кластеров', num: true, fmt: v => (v === null ? '' : String(v)) },
        { key: 'clusterNames', title: 'Кластеры' },
        { key: 'stateText', title: 'Состояние', cls: levelClass },
        { key: 'host', title: 'Хост', hidden: true },
        { key: 'port', title: 'Порт', num: true, hidden: true },
      ],
      onOpen: r => editServerEntry(r.entry),
      contextItems: rows => {
        const r = rows.length === 1 ? rows[0] : null;
        return [
          { text: 'Изменить…', hidden: !r, action: () => editServerEntry(r.entry) },
          { text: 'Открыть сервер', hidden: !r || !findServer(r?.key), action: () => select({ type: 'server', serverKey: r.key }) },
          '-',
          { text: rows.length > 1 ? `Удалить из консоли (${rows.length})…` : 'Удалить из консоли…', danger: true, action: () => removeServers(rows) },
        ];
      },
      toolbar: [
        el('button', { class: 'btn', title: 'Перечитать реестр и опросить серверы', onclick: async () => { await loadTree(); await loadRegistry(); } }, 'Обновить'),
        el('button', { class: 'btn', title: 'Найти серверы RAS на хостах из Console:Discovery:Servers', onclick: runDiscovery }, 'Обнаружить'),
        el('button', { class: 'btn btn-accent', onclick: () => editServerEntry(null) }, 'Добавить сервер…'),
      ],
    });
  }
  if (view === 'infobases') {
    return new DataGrid({
      id: 'home-infobases',
      rowKey: r => r.key,
      title: r => `База ${r.name}`,
      filters: [envSelect(), lockSelect('home-infobases:lockFilter', () => renderHome())],
      columns: [
        { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
        { key: 'name', title: 'База', main: true },
        { key: 'description', title: 'Описание' },
        {
          key: 'sessionsDeny',
          title: 'Сеансы',
          fmt: (v, r) => (r.sessionsDeny === true ? 'Заблокированы' : r.sessionsDeny === false ? 'Разрешены' : '—'),
          badge: r => (r.sessionsDeny === true ? 'error' : r.sessionsDeny === false ? 'ok' : 'muted'),
        },
        {
          key: 'scheduledJobsDeny',
          title: 'Регламентные',
          fmt: (v, r) => (r.scheduledJobsDeny === true ? 'Запрещены' : r.scheduledJobsDeny === false ? 'Разрешены' : '—'),
          badge: r => (r.scheduledJobsDeny === true ? 'warn' : r.scheduledJobsDeny === false ? 'ok' : 'muted'),
        },
        { key: 'cluster', title: 'Кластер' },
        { key: 'address', title: 'Агент' },
        { key: 'server', title: 'Сервер RAS' },
        { key: 'id', title: 'UUID', hidden: true },
      ],
      selectable: true,
      onOpen: r => select({ type: 'infobase', serverKey: r.serverKey, clusterId: r.clusterId, infobaseId: r.id, infobaseName: r.name }),
      contextItems: rows => {
        const r = rows.length === 1 ? rows[0] : null;
        return [
          ...infobaseMenu(null, rows, () => loadAllInfobases(true)).slice(0, 2),
          ...[['sessions', 'Сеансы (пользователи)'], ['connections', 'Соединения'], ['locks', 'Блокировки']].map(([tab, text]) => ({
            text,
            hidden: !r,
            action: () => {
              storage.set('infobase:tab', tab);
              select({ type: 'infobase', serverKey: r.serverKey, clusterId: r.clusterId, infobaseId: r.id, infobaseName: r.name });
            },
          })),
          { text: 'Кластер', hidden: !r, action: () => select({ type: 'cluster', serverKey: r.serverKey, clusterId: r.clusterId, section: 'infobases' }) },
          ...infobaseMenu(null, rows, () => loadAllInfobases(true)).slice(2),
        ];
      },
      toolbar: homeToolbar(),
    });
  }
}

function registryRows() {
  const nodes = new Map(state.tree.map(n => [n.server.key, n]));
  return (state.registry || []).filter(entry => state.env === 'ALL' || (entry.group || '').trim().toUpperCase() === state.env).map(entry => {
    const node = nodes.get(entry.key);
    const level = !node ? 'muted' : node.error ? 'error' : 'ok';
    return {
      entry, key: entry.key, env: entry.group || '', host: entry.host, port: entry.port, description: entry.description || '',
      source: entry.discovered ? 'Обнаружение' : 'Вручную', agentVersion: node?.agentVersion || '',
      clusters: node && !node.error ? node.clusters.length : null,
      clusterNames: node ? node.clusters.map(c => c.name).join(', ') : '',
      stateText: !node ? 'Не опрошен' : node.error || 'Доступен', level,
    };
  });
}

async function loadRegistry() {
  if (!state.me.isSuperAdmin) return;
  try {
    state.registry = await api('GET', '/api/registry');
  } catch (e) {
    toast(e.message, 'error');
    return;
  }
  renderMetrics();
  if (state.view === 'registry' && !state.selected) renderHome();
}

async function removeServers(rows) {
  if (!state.me.isSuperAdmin) {
    toast('Удаление серверов доступно только администраторам сервиса', 'error');
    return;
  }
  const names = rows.slice(0, 8).map(r => r.key).join(', ') + (rows.length > 8 ? ` и ещё ${rows.length - 8}` : '');
  const note = rows.some(r => r.entry.discovered) ? ' Найденные обнаружением серверы больше не добавятся автоматически, пока их не добавят вручную.' : '';
  if (!await confirmWithPasswordDialog('Удаление серверов из консоли', `Удалить из консоли: ${names}? Кластеры 1С не изменятся.${note}`, { okText: 'Удалить серверы', danger: true })) return;
  let done = 0;
  for (const row of rows) {
    try {
      await api('DELETE', `/api/registry/${encodeURIComponent(row.key)}`);
      done++;
    } catch (e) {
      toast(`${row.key}: ${e.message}`, 'error');
    }
  }
  toast(`Удалено серверов: ${done} из ${rows.length}`, done ? 'ok' : 'error');
  await loadTree();
  await loadRegistry();
}

// ---------- Ключи защиты: службы и мониторы серверов лицензий ----------

const LICENSE_SOURCES = { LegacyHasp: 'NetHASP', Slk: '1С:СЛК', Guardant: 'Guardant', Sentinel: 'Sentinel' };
const LICENSE_HEALTH = { Ok: ['Норма', 'ok'], Warn: ['Внимание', 'warn'], Error: ['Ошибка', 'error'] };

/** Отчёт опроса; force или ещё не опрошено — внеочередной опрос (ответ после его завершения). */
async function loadKeys(force = false) {
  while (state.keysLoading) {
    await state.keysLoading.catch(() => {});
    if (!force) return;
    force = false;
  }
  state.keysLoading = (async () => {
    try {
      let report = await api('GET', '/api/licenses');
      if (report.enabled && (force || !report.checkedAt || report.isRunning)) {
        state.keys = { ...report, isRunning: true };
        renderKeysIfShown();
        report = await api('POST', '/api/licenses/refresh');
      }
      state.keys = report;
      state.keysError = '';
    } catch (e) {
      state.keysError = e.message;
    }
  })().finally(() => {
    state.keysLoading = null;
    renderMetrics();
    renderKeysIfShown();
  });
  return state.keysLoading;
}

function renderKeysIfShown() {
  if (state.view === 'keys' && !state.selected) renderKeys();
}

const keysEnvMatches = h => state.env === 'ALL' || (h.environment || '').toUpperCase() === state.env;

function keyHostRows() {
  return (state.keys?.hosts || []).filter(keysEnvMatches).map(h => ({
    ...h, key: h.host, env: h.environment,
    healthText: LICENSE_HEALTH[h.health]?.[0] || h.health,
    servicesText: h.servicesError ? 'не прочитаны (WMI)' : h.services.map(s => `${s.name}: ${SERVICE_STATES[s.state] || s.state}`).join(', ') || 'нет',
    monitorsText: h.endpoints.map(e => `${LICENSE_SOURCES[e.source]}: ${e.ok ? `${e.licenses} лиц.` : e.refused ? `закрыт (${e.error})` : 'не отвечает'}`).join(', '),
    licenseCount: h.licenses.length,
    activeCount: h.licenses.filter(l => l.active).length,
    clientCount: new Set(h.licenses.flatMap(l => l.clients)).size,
    problemsText: h.problems.join('\n'),
  }));
}

function pluralRu(n, one, few, many) {
  const m10 = n % 10, m100 = n % 100;
  if (m10 === 1 && m100 !== 11) return one;
  if (m10 >= 2 && m10 <= 4 && (m100 < 10 || m100 >= 20)) return few;
  return many;
}

function keyLicenseRows() {
  return (state.keys?.hosts || []).filter(keysEnvMatches).flatMap(h => h.licenses.map((l, i) => {
    const isSw = l.medium === 'Программная' ||
      (l.source === 'Slk' && (l.licenseType?.includes('virtual') || l.licenseType?.toLowerCase().includes('программн'))) ||
      (l.source === 'Sentinel' && (l.licenseType?.includes('-SL') || l.licenseType?.startsWith('SL')));
    const medium = isSw ? 'Программная' : 'Аппаратная';
    const isServer = (l.licenseType || '').toLowerCase().includes('сервер') || (l.product || '').toLowerCase().includes('сервер');
    const total = (l.total != null && l.total > 0) ? l.total : (isServer ? 1 : null);
    const inUse = l.inUse ?? (l.clients?.length > 0 ? l.clients.length : null);
    const free = (total != null && inUse != null) ? Math.max(0, total - inUse) : null;
    const loadPct = (total != null && total > 0 && inUse != null) ? Math.min(100, Math.round((inUse / total) * 100)) : null;

    let loadTone = 'muted';
    let loadText = '—';
    if (loadPct != null) {
      loadText = `${loadPct}%`;
      if (inUse >= total && total > 0) {
        loadTone = 'danger';
        loadText = '100% (занято)';
      } else if (loadPct >= 80) {
        loadTone = 'warn';
      } else if (loadPct > 0) {
        loadTone = 'ok';
      }
    }

    const full = l.active && total != null && total > 0 && inUse != null && inUse >= total;
    const tone = !l.active ? 'muted' : full ? 'warn' : 'ok';
    const stateText = !l.active ? 'Неактивна' : full ? 'Заняты все места' : 'Активна';

    let modelText = l.licenseType || '—';
    if (!isSw) {
      if (l.source === 'Guardant') modelText = 'Guardant Net II (USB)';
      else if (l.source === 'Sentinel') {
        modelText = l.product?.toLowerCase().includes('далион') ? 'Sentinel HL (Далион)' : (l.licenseType || 'Sentinel HL (USB)');
      } else if (l.source === 'Slk') {
        modelText = 'Катран СЛК (USB)';
      }
    } else {
      if (l.source === 'Slk') {
        modelText = l.licenseType || '1С:СЛК 3.0 (Программная)';
      } else if (l.source === 'Sentinel') {
        modelText = l.licenseType || 'Sentinel HASP-SL';
      }
    }

    const seatsText = isServer ? '1 серверная' : (total != null && total > 0 ? `${total} ${pluralRu(total, 'место', 'места', 'мест')}` : (l.total === -1 || l.total === 0 ? 'Безлимит' : '—'));
    const inUseText = inUse != null ? String(inUse) : '—';
    const freeText = free != null ? String(free) : '—';

    let keyIdText = l.keyId || '—';
    if (l.source === 'Guardant' && l.keyId && !l.keyId.startsWith('0x') && /^\d+$/.test(l.keyId)) {
      try { keyIdText = '0x' + parseInt(l.keyId, 10).toString(16).toUpperCase(); } catch {}
    }

    const seriesText = l.series ? (l.source === 'Sentinel' ? `фича ${l.series}` : `серия ${l.series}`) : '—';

    const mediumHtml = el('span', { class: `keys-medium-chip ${isSw ? 'keys-medium-soft' : 'keys-medium-hard'}` },
      el('span', { class: 'material-symbols-outlined', style: 'font-size: 13px;' }, isSw ? 'cloud' : 'usb'),
      isSw ? 'Программная' : 'Аппаратная'
    );

    return {
      ...l,
      key: `${h.host}|${i}`,
      host: h.host,
      env: h.environment,
      isSoftware: isSw,
      medium,
      mediumHtml,
      sourceText: LICENSE_SOURCES[l.source] || l.source,
      modelText,
      total,
      inUse,
      free,
      loadPct,
      loadTone,
      loadText,
      seatsText,
      inUseText,
      freeText,
      keyIdText,
      seriesText,
      stateText,
      tone,
      clientCount: l.clients?.length || 0,
      clientsText: (l.clients || []).join('\n'),
    };
  }));
}

/** Бейдж на каждую службу: работает — мятный, остановлена — красный, отключена — серый. */
function serviceBadges(row) {
  if (row.servicesError) return badge('WMI недоступен', 'warn');
  if (!row.services.length) return badge('нет служб', 'muted');
  return el('span', { class: 'badge-list' }, row.services.map(s => {
    const disabled = s.startMode === 'Disabled' && s.state !== 'Running';
    const text = s.state === 'Running' ? s.name : `${s.name}: ${disabled ? 'отключена' : (SERVICE_STATES[s.state] || s.state).toLowerCase()}`;
    return badge(text, disabled ? 'muted' : serviceStateTone(s.state));
  }));
}

/** Монитор ответил — число лицензий; ответил кодом HTTP (закрыт удалённый доступ) — серый; молчит — серый. */
function monitorBadges(row) {
  if (!row.endpoints.length) return row.servicesError ? badge('нет ответа', 'muted') : '';
  return el('span', { class: 'badge-list' }, row.endpoints.map(e => {
    const name = LICENSE_SOURCES[e.source];
    const item = e.ok ? badge(`${name} · ${e.licenses}`, 'ok') : e.refused ? badge(`${name} · закрыт`, 'muted') : badge(`${name} недоступен`, 'muted');
    item.title = e.ok ? `${e.address}: лицензий ${e.licenses}` : `${e.address}: ${e.error}`;
    return item;
  }));
}

/** Первая проблема и «+N»; полный список — во всплывающей подсказке ячейки. */
function problemList(row) {
  if (!row.problems.length) return el('span', { class: 'cell-muted' }, '—');
  return el('span', { class: `problem-line ${LICENSE_HEALTH[row.health]?.[1] || 'warn'}` },
    row.problems[0], row.problems.length > 1 ? el('span', { class: 'problem-more' }, ` +${row.problems.length - 1}`) : null);
}

function openMonitor(endpoint) {
  const path = endpoint.source === 'Guardant' ? '/monitor.htm' : '/';
  window.open(`http://${endpoint.address}${path}`, '_blank', 'noopener');
}

function createKeysView() {
  const software = new DataGrid({
    id: 'home-key-software',
    rowKey: r => r.key,
    title: r => `${r.product} — ${r.host}`,
    filters: [envSelect()],
    columns: [
      { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
      { key: 'product', title: 'Продукт / Лицензия', main: true },
      { key: 'modelText', title: 'Тип лицензии' },
      { key: 'seatsText', title: 'Всего мест', num: true },
      { key: 'inUseText', title: 'Занято', num: true },
      { key: 'freeText', title: 'Свободно', num: true },
      { key: 'loadText', title: 'Загрузка', badge: r => r.loadTone },
      { key: 'stateText', title: 'Состояние', badge: r => r.tone },
      { key: 'host', title: 'Сервер' },
      { key: 'sourceText', title: 'Источник', badge: r => ({ Slk: 'info', Guardant: 'violet', Sentinel: 'muted' }), hidden: true },
      { key: 'keyIdText', title: 'Рег. номер / С/Н', hidden: true },
      { key: 'seriesText', title: 'Серия / фича', hidden: true },
      { key: 'clientCount', title: 'Сеансов', num: true, hint: 'Процессы и хосты, использующие лицензию', hidden: true },
      { key: 'organization', title: 'Организация', hidden: true },
      { key: 'status', title: 'Статус на сервере', hidden: true },
      { key: 'clientsText', title: 'Кто держит', hidden: true },
    ],
    toolbar: [el('button', { class: 'btn', title: 'Опросить службы и мониторы лицензий заново', onclick: () => loadKeys(true) }, 'Обновить')],
  });

  const hardware = new DataGrid({
    id: 'home-key-hardware',
    rowKey: r => r.key,
    title: r => `${r.product} — ${r.host}`,
    filters: [envSelect()],
    columns: [
      { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
      { key: 'product', title: 'Продукт / Ключ', main: true },
      { key: 'modelText', title: 'Модель USB-ключа' },
      { key: 'seatsText', title: 'Всего мест', num: true },
      { key: 'inUseText', title: 'Занято', num: true },
      { key: 'freeText', title: 'Свободно', num: true },
      { key: 'loadText', title: 'Загрузка', badge: r => r.loadTone },
      { key: 'stateText', title: 'Состояние', badge: r => r.tone },
      { key: 'host', title: 'Сервер' },
      { key: 'sourceText', title: 'Источник', badge: r => ({ Slk: 'info', Guardant: 'violet', Sentinel: 'muted' }), hidden: true },
      { key: 'keyIdText', title: 'ID ключа (Dongle ID)', hidden: true },
      { key: 'seriesText', title: 'Серия / фича', hidden: true },
      { key: 'clientCount', title: 'Сеансов', num: true, hidden: true },
      { key: 'status', title: 'Статус ключа', hidden: true },
      { key: 'clientsText', title: 'Кто держит', hidden: true },
    ],
    toolbar: [el('button', { class: 'btn', title: 'Опросить службы и мониторы лицензий заново', onclick: () => loadKeys(true) }, 'Обновить')],
  });

  const licenses = new DataGrid({
    id: 'home-key-licenses',
    rowKey: r => r.key,
    title: r => `${r.product} — ${r.host}`,
    filters: [envSelect()],
    columns: [
      { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
      { key: 'medium', title: 'Носитель', render: r => r.mediumHtml },
      { key: 'product', title: 'Продукт / Лицензия', main: true },
      { key: 'modelText', title: 'Тип / Модель' },
      { key: 'seatsText', title: 'Всего мест', num: true },
      { key: 'inUseText', title: 'Занято', num: true },
      { key: 'freeText', title: 'Свободно', num: true },
      { key: 'loadText', title: 'Загрузка', badge: r => r.loadTone },
      { key: 'stateText', title: 'Состояние', badge: r => r.tone },
      { key: 'host', title: 'Сервер' },
      { key: 'sourceText', title: 'Источник', badge: r => ({ Slk: 'info', Guardant: 'violet', Sentinel: 'muted' }), hidden: true },
      { key: 'keyIdText', title: 'Ключ / Номер', hidden: true },
      { key: 'seriesText', title: 'Серия / фича', hidden: true },
      { key: 'clientCount', title: 'Сеансов', num: true, hidden: true },
      { key: 'organization', title: 'Организация', hidden: true },
      { key: 'status', title: 'Статус', hidden: true },
      { key: 'clientsText', title: 'Кто держит', hidden: true },
    ],
    toolbar: [el('button', { class: 'btn', title: 'Опросить службы и мониторы лицензий заново', onclick: () => loadKeys(true) }, 'Обновить')],
  });

  const hosts = new DataGrid({
    id: 'home-key-hosts',
    rowKey: r => r.key,
    title: r => `Сервер ключей ${r.host}`,
    filters: [envSelect()],
    columns: [
      { key: 'env', title: 'Среда', badge: r => envTone(r.env), render: (r, text) => envBadge(text) },
      { key: 'host', title: 'Сервер', main: true },
      { key: 'healthText', title: 'Состояние', badge: r => LICENSE_HEALTH[r.health]?.[1] },
      { key: 'problemsText', title: 'Проблемы', render: problemList, hint: 'Первая проблема; все — в подсказке и в «Инфо»' },
      { key: 'servicesText', title: 'Службы', render: serviceBadges },
      { key: 'monitorsText', title: 'Мониторы лицензий', render: monitorBadges },
      { key: 'licenseCount', title: 'Лицензий', num: true },
      { key: 'activeCount', title: 'Активных', num: true },
      { key: 'clientCount', title: 'Подключений', num: true, hint: 'Разные процессы и хосты, которые держат лицензии этого сервера' },
      { key: 'servicesError', title: 'Ошибка WMI', hidden: true },
    ],
    onOpen: r => showKeyLicenses(r.host),
    contextItems: rows => {
      const row = rows[0];
      return [
        { text: 'Лицензии сервера', action: () => showKeyLicenses(row.host) },
        ...row.endpoints.filter(e => e.ok).map(e => ({ text: `Открыть монитор ${LICENSE_SOURCES[e.source]} (${e.address})`, action: () => openMonitor(e) })),
      ];
    },
    toolbar: [el('button', { class: 'btn', title: 'Опросить службы и мониторы лицензий заново', onclick: () => loadKeys(true) }, 'Обновить')],
  });

  const metaSw = el('span', { class: 'section-meta' });
  const metaHw = el('span', { class: 'section-meta' });
  const metaAll = el('span', { class: 'section-meta' });
  const metaHosts = el('span', { class: 'section-meta' });

  const noteSw = el('span', { class: 'section-note' });
  const noteHw = el('span', { class: 'section-note' });
  const noteAll = el('span', { class: 'section-note' });
  const noteHosts = el('span', { class: 'section-note' });

  const group = panelGroup('keys', [
    { title: 'Программные лицензии', element: sectionBlock({ title: 'Программные лицензии', meta: metaSw, note: noteSw, body: software.element, fit: true }) },
    { title: 'Аппаратные ключи', element: sectionBlock({ title: 'Аппаратные ключи и NetHASP', meta: metaHw, note: noteHw, body: hardware.element, fit: true }) },
    { title: 'Все лицензии', element: sectionBlock({ title: 'Все лицензии', meta: metaAll, note: noteAll, body: licenses.element, fit: true }) },
    { title: 'Серверы ключей', element: sectionBlock({ title: 'Серверы ключей', meta: metaHosts, note: noteHosts, body: hosts.element, fit: true }) },
  ], 'tabs');

  const cardSoft = el('div', { class: 'keys-kpi-card', onclick: () => group.show(0) });
  const cardHard = el('div', { class: 'keys-kpi-card', onclick: () => group.show(1) });
  const cardHosts = el('div', { class: 'keys-kpi-card', onclick: () => group.show(3) });
  const kpiBar = el('div', { class: 'keys-kpi-bar' }, cardSoft, cardHard, cardHosts);

  const element = el('div', { class: 'keys-view-wrap' }, kpiBar, group.element);

  return { element, group, software, hardware, licenses, hosts, metaSw, metaHw, metaAll, metaHosts, noteSw, noteHw, noteAll, noteHosts, cardSoft, cardHard, cardHosts };
}

function keysView() {
  if (!state.keysView) state.keysView = createKeysView();
  return state.keysView;
}

function showKeyLicenses(host) {
  const { licenses, software, hardware, group } = keysView();
  const filter = [{ key: 'host', value: host }];
  software.filters = filter;
  hardware.filters = filter;
  licenses.filters = filter;
  software.renderBody();
  hardware.renderBody();
  licenses.renderBody();
  if (group.isTabs()) group.show(2);
}

function renderKeys() {
  const view = keysView();
  const report = state.keys;

  [view.hosts, view.software, view.hardware, view.licenses].forEach(grid => {
    const box = grid.element.querySelector('.env-select');
    if (box) fillKeysEnvSelect(box);
  });

  const allRows = keyLicenseRows();
  const swRows = allRows.filter(r => r.isSoftware);
  const hwRows = allRows.filter(r => !r.isSoftware);
  const hostRows = keyHostRows();

  view.hosts.setRows(hostRows);
  view.software.setRows(swRows);
  view.hardware.setRows(hwRows);
  view.licenses.setRows(allRows);

  const swCount = swRows.length;
  const swTotal = swRows.reduce((sum, r) => sum + (r.total || 0), 0);
  const swInUse = swRows.reduce((sum, r) => sum + (r.inUse || 0), 0);
  const swFree = Math.max(0, swTotal - swInUse);
  const swPct = swTotal > 0 ? Math.min(100, Math.round((swInUse / swTotal) * 100)) : 0;

  const hwCount = hwRows.length;
  const hwTotal = hwRows.reduce((sum, r) => sum + (r.total || 0), 0);
  const hwInUse = hwRows.reduce((sum, r) => sum + (r.inUse || 0), 0);
  const hwFree = Math.max(0, hwTotal - hwInUse);
  const hwPct = hwTotal > 0 ? Math.min(100, Math.round((hwInUse / hwTotal) * 100)) : 0;

  const hosts = report?.hosts || [];
  const errors = hosts.filter(h => h.health === 'Error').length;
  const warnings = hosts.filter(h => h.health === 'Warn').length;
  const hostsOk = Math.max(0, hosts.length - errors - warnings);

  view.cardSoft.innerHTML = `
    <div class="keys-kpi-head">
      <div class="keys-kpi-title">
        <span class="material-symbols-outlined keys-kpi-icon" style="color: var(--color-info);">cloud</span>
        <span>Программные лицензии</span>
      </div>
      <span class="badge ${swPct >= 80 ? 'badge-warn' : 'badge-ok'}">${swPct}% занято</span>
    </div>
    <div class="keys-kpi-main">
      <div class="keys-kpi-val">${swCount} <span class="keys-kpi-unit">лиц.</span></div>
      <div style="text-align: right;">
        <span style="font-size: 15px; font-weight: var(--font-weight-medium); color: var(--text-primary); font-variant-numeric: tabular-nums;">${swInUse}</span>
        <span style="font-size: 12px; color: var(--text-muted);"> / ${swTotal} мест</span>
      </div>
    </div>
    <div class="keys-kpi-sub">
      <span>Свободно: <b>${swFree}</b> мест</span>
      <span>СЛК 3.0 / HASP-SL</span>
    </div>
    <div class="keys-progress-track">
      <div class="keys-progress-bar" style="width: ${Math.min(100, swPct)}%; background: ${swPct >= 90 ? 'var(--color-danger)' : swPct >= 75 ? 'var(--color-warning)' : 'var(--color-info)'};"></div>
    </div>
  `;

  view.cardHard.innerHTML = `
    <div class="keys-kpi-head">
      <div class="keys-kpi-title">
        <span class="material-symbols-outlined keys-kpi-icon" style="color: var(--color-violet);">usb</span>
        <span>Аппаратные USB-ключи</span>
      </div>
      <span class="badge ${hwPct >= 80 ? 'badge-warn' : 'badge-ok'}">${hwPct}% занято</span>
    </div>
    <div class="keys-kpi-main">
      <div class="keys-kpi-val">${hwCount} <span class="keys-kpi-unit">ключей</span></div>
      <div style="text-align: right;">
        <span style="font-size: 15px; font-weight: var(--font-weight-medium); color: var(--text-primary); font-variant-numeric: tabular-nums;">${hwInUse}</span>
        <span style="font-size: 12px; color: var(--text-muted);"> / ${hwTotal} мест</span>
      </div>
    </div>
    <div class="keys-kpi-sub">
      <span>Свободно: <b>${hwFree}</b> мест</span>
      <span>Guardant / Sentinel / HASP</span>
    </div>
    <div class="keys-progress-track">
      <div class="keys-progress-bar" style="width: ${Math.min(100, hwPct)}%; background: ${hwPct >= 90 ? 'var(--color-danger)' : hwPct >= 75 ? 'var(--color-warning)' : 'var(--color-violet)'};"></div>
    </div>
  `;

  view.cardHosts.innerHTML = `
    <div class="keys-kpi-head">
      <div class="keys-kpi-title">
        <span class="material-symbols-outlined keys-kpi-icon" style="color: var(--accent-text);">dns</span>
        <span>Серверы ключей</span>
      </div>
      <span class="badge ${errors > 0 ? 'badge-danger' : warnings > 0 ? 'badge-warn' : 'badge-ok'}">${errors > 0 ? `${errors} ошибки` : warnings > 0 ? `${warnings} внимание` : 'В норме'}</span>
    </div>
    <div class="keys-kpi-main">
      <div class="keys-kpi-val">${hosts.length} <span class="keys-kpi-unit">хостов</span></div>
      <div style="text-align: right;">
        <span style="font-size: 15px; font-weight: var(--font-weight-medium); color: var(--text-primary); font-variant-numeric: tabular-nums;">${hostsOk}</span>
        <span style="font-size: 12px; color: var(--text-muted);"> онлайн</span>
      </div>
    </div>
    <div class="keys-kpi-sub">
      <span>Ошибок: <b>${errors}</b> · Внимание: <b>${warnings}</b></span>
      <span>Службы WMI и порты</span>
    </div>
    <div class="keys-progress-track">
      <div class="keys-progress-bar" style="width: ${hosts.length ? Math.round((hostsOk / hosts.length) * 100) : 0}%; background: ${errors > 0 ? 'var(--color-danger)' : warnings > 0 ? 'var(--color-warning)' : 'var(--color-ok)'};"></div>
    </div>
  `;

  const statusNote = state.keysError ? `Ошибка: ${state.keysError}`
    : !report ? 'Загрузка…'
      : !report.enabled ? 'Мониторинг выключен: заполните Console:Licenses:Servers в appsettings.json'
        : report.isRunning ? 'Идёт опрос служб и мониторов лицензий…'
          : `Опрос каждые ${report.intervalMinutes} мин · последний ${report.checkedAt ? fmtDate(report.checkedAt) : '—'}` + (report.monitorNote ? ' · ' + report.monitorNote : '');

  view.noteSw.textContent = statusNote;
  view.noteHw.textContent = statusNote;
  view.noteAll.textContent = statusNote;
  view.noteHosts.textContent = statusNote;

  view.metaSw.textContent = swRows.length ? `${swRows.length} лиц. · ${swTotal} мест` : '';
  view.metaHw.textContent = hwRows.length ? `${hwRows.length} ключей · ${hwTotal} мест` : '';
  view.metaAll.textContent = allRows.length ? `${allRows.length} поз.` : '';
  view.metaHosts.textContent = hosts.length ? `${hosts.length}${errors ? ` · ошибок ${errors}` : ''}${warnings ? ` · внимание ${warnings}` : ''}` : '';
}

/** Среды из списка серверов ключей: они могут не совпадать со средами серверов RAS. */
function fillKeysEnvSelect(box) {
  const groups = [...new Set((state.keys?.hosts || []).map(h => (h.environment || '').toUpperCase()).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'ru'));
  if (state.env !== 'ALL' && !groups.includes(state.env)) groups.push(state.env);
  box.replaceChildren(el('option', { value: 'ALL' }, 'Все среды'), ...groups.map(g => el('option', { value: g }, g)));
  box.value = state.env;
}

function showKeys() {
  state.refreshCurrent = () => loadKeys();
  setBreadcrumbs();
  setContent(keysView().element);
  renderMetrics();
  renderNav();
  renderKeys();
  if (!state.keys) loadKeys();
}

// ---------- Хранилища конфигураций 1С (HTTPS) ----------

let repoPlatformFilter = 'ALL';

async function loadRepositories(force = false) {
  if (state.repositoriesLoading) {
    if (!force) return state.repositoriesLoading;
    await state.repositoriesLoading;
    if (state.repositoriesLoading) return state.repositoriesLoading;
  }

  state.repositoriesLoading = (async () => {
    try {
      const report = force ? await api('POST', '/api/repositories/refresh') : await api('GET', '/api/repositories');
      if (state.repositories?.loadedAt === report.loadedAt && state.repositories && !state.repositoriesError && !force) return;
      state.repositories = report;
      state.repositoriesError = '';
      renderMetrics();
      renderRepositoriesIfShown();
    } catch (e) {
      state.repositoriesError = e.message;
      renderRepositoriesIfShown();
    }
  })().finally(() => {
    state.repositoriesLoading = null;
  });
  return state.repositoriesLoading;
}

function renderRepositoriesIfShown() {
  if (state.view === 'repositories' && !state.selected) renderRepositories();
}

function platformPill(platform) {
  const p = String(platform || '').trim();
  const cls = p.startsWith('8.1') ? 'p-81' : p.startsWith('8.5') ? 'p-85' : 'p-83';
  return el('span', { class: `platform-pill ${cls}` }, p || '1С');
}

function httpsRepositoryItems(report = state.repositories) {
  return (report?.items || []).filter(r => preferredRepoAddress(r));
}

function findRepositoryForInfobase(infobaseName) {
  if (!infobaseName) return null;
  const repositories = httpsRepositoryItems();
  const target = infobaseName.trim().toLowerCase();
  let found = repositories.find(r => r.name.toLowerCase() === target);
  if (found) return found;
  found = repositories.find(r => {
    const rn = r.name.toLowerCase();
    return target === rn || rn.includes(target) || target.includes(rn);
  });
  return found || null;
}

function preferredRepoAddress(repo) {
  return [repo.preferredAddress, repo.shortAddress, repo.newAddress].find(url => /^https:\/\//i.test(url || '')) || '';
}

function repoAddressCell(r) {
  if (!r) return el('span', { class: 'cell-muted' }, '—');
  const url = preferredRepoAddress(r);
  if (!url) return el('span', { class: 'cell-muted' }, '—');
  return el('div', { class: 'repo-address' },
    el('span', { class: 'repo-short-tag' }, 'HTTPS'),
    el('span', { class: 'repo-addr-text selectable-text mono', title: url, translate: 'no' }, url),
    el('button', {
      class: 'repo-copy-btn',
      'aria-label': 'Скопировать адрес хранилища',
      title: 'Скопировать адрес хранилища',
      onclick: e => {
        e.stopPropagation();
        copyText(url, 'Адрес хранилища скопирован');
      },
    }, icon('content_copy'))
  );
}

function repoDiskPathCell(path) {
  if (!path) return el('span', { class: 'cell-muted' }, '—');
  return el('span', { class: 'repo-addr-text selectable-text mono', title: path }, path);
}

function showRepositoryDetail(repo) {
  if (!repo) return;
  const diskPath = repo.directory || repo.diskPath || '';
  const shortUrl = repo.shortAddress;
  const address = preferredRepoAddress(repo);
  const cliParam = address ? `/ConfigurationRepositoryF "${address}"` : '';

  openModal({
    title: `Хранилище 1С: ${repo.name}`,
    wide: true,
    body: [
      el('div', { class: 'details-toolbar', style: 'margin-bottom: 12px; justify-content: flex-end; gap: 8px;' },
        el('button', {
          class: 'btn btn-accent',
          disabled: !address,
          onclick: () => copyText(address, 'Адрес хранилища скопирован')
        }, icon('content_copy'), 'Копировать адрес'),
        el('button', {
          class: 'btn',
          onclick: () => {
            const lines = [
              `Имя хранилища:\t${repo.name}`,
              `Платформа:\t${repo.platform || ''}`,
              `Короткий HTTPS адрес:\t${shortUrl || '—'}`,
              `Канонический HTTPS:\t${repo.newAddress || '—'}`,
              `Каталог на диске:\t${diskPath || '—'}`,
              `Параметр запуска:\t${cliParam || '—'}`,
              `Изменено:\t${repo.lastModified ? fmtDate(repo.lastModified) : '—'}`,
              `Примечание:\t${repo.note || '—'}`
            ];
            copyText(lines.join('\r\n'), 'Все данные хранилища скопированы');
          }
        }, 'Копировать всё')
      ),
      el('div', { class: 'repo-detail-grid' },
        el('span', { class: 'repo-detail-label' }, 'Имя хранилища:'),
        el('span', { class: 'repo-detail-val selectable-text', style: 'font-weight: 600;' }, repo.name),

        el('span', { class: 'repo-detail-label' }, 'Платформа:'),
        el('span', {}, platformPill(repo.platform)),

        el('span', { class: 'repo-detail-label' }, 'Короткий HTTPS адрес:'),
        el('div', { class: 'repo-url-row' },
          el('span', { class: 'repo-detail-val selectable-text mono', style: 'color: var(--color-ok);' }, shortUrl || '—'),
          shortUrl ? el('button', { class: 'repo-copy-btn', title: 'Скопировать короткий адрес', onclick: () => copyText(shortUrl, 'Короткий HTTPS адрес скопирован') }, icon('content_copy')) : null),

        el('span', { class: 'repo-detail-label' }, 'Канонический HTTPS:'),
        el('div', { class: 'repo-url-row' },
          el('span', { class: 'repo-detail-val selectable-text mono' }, repo.newAddress || '—'),
          repo.newAddress ? el('button', { class: 'repo-copy-btn', title: 'Скопировать канонический адрес', onclick: () => copyText(repo.newAddress, 'Канонический адрес скопирован') }, icon('content_copy')) : null),

        el('span', { class: 'repo-detail-label' }, 'Каталог на диске:'),
        el('span', { class: 'repo-detail-val selectable-text mono' }, diskPath || '—'),

        el('span', { class: 'repo-detail-label' }, 'Параметр запуска 1С:'),
        el('div', { class: 'repo-url-row' },
          el('span', { class: 'repo-detail-val selectable-text mono' }, cliParam || '—'),
          cliParam ? el('button', { class: 'repo-copy-btn', title: 'Скопировать параметр запуска', onclick: () => copyText(cliParam, 'Параметр запуска скопирован') }, icon('terminal')) : null),

        el('span', { class: 'repo-detail-label' }, 'Изменено:'),
        el('span', { class: 'repo-detail-val' }, repo.lastModified ? fmtDate(repo.lastModified) : '—'),

        el('span', { class: 'repo-detail-label' }, 'Примечание:'),
        el('span', {}, repo.note || '—')),
      el('div', { class: 'modal-note', style: 'margin-top: 14px;' },
        'В Конфигураторе 1С используйте меню: «Конфигурация» → «Хранилище конфигурации» → «Подключиться к хранилищу». Скопируйте адрес из карточки хранилища.')
    ],
    buttons: [{ text: 'Закрыть' }],
  });
}

let repoPortFilter = 0;

function createRepositoriesView() {
  const filterSelect = el('select', { class: 'env-select', 'aria-label': 'Экземпляр crserver', title: 'Фильтр по экземпляру crserver / порту' },
    el('option', { value: 'ALL' }, 'Все порты'));

  filterSelect.addEventListener('change', () => {
    const val = filterSelect.value;
    repoPortFilter = val === 'ALL' ? 0 : (parseInt(val, 10) || 0);
    renderRepositories();
  });

  const grid = new DataGrid({
    id: 'home-repositories',
    rowKey: r => r.name,
    title: r => `Хранилище ${r.name}`,
    filters: [filterSelect],
    columns: [
      { key: 'name', title: 'Хранилище', main: true },
      { key: 'platform', title: 'Платформа', render: (r, text) => platformPill(text) },
      { key: 'newAddress', title: 'Адрес HTTPS', fmt: (_, r) => preferredRepoAddress(r), render: r => repoAddressCell(r) },
      { key: 'directory', title: 'Каталог', render: (r, text) => repoDiskPathCell(text || r.diskPath) },
      { key: 'lastModified', title: 'Изменено', fmt: fmtDate },
      { key: 'note', title: 'Примечание' },
    ],
    emptyIcon: 'repository',
    emptyTitle: 'Хранилища с HTTPS не найдены',
    onOpen: r => showRepositoryDetail(r),
    contextItems: (_, r) => {
      const diskPath = r.directory || r.diskPath;
      const address = preferredRepoAddress(r);
      return [
        { text: 'Свойства хранилища…', action: () => showRepositoryDetail(r) },
        r.shortAddress ? { text: 'Копировать короткий HTTPS-адрес', action: () => copyText(r.shortAddress, 'Короткий HTTPS-адрес скопирован') } : null,
        r.newAddress ? { text: 'Копировать HTTPS-адрес', action: () => copyText(r.newAddress, 'HTTPS-адрес скопирован') } : null,
        address ? { text: 'Копировать параметр запуска', action: () => copyText(`/ConfigurationRepositoryF "${address}"`, 'Параметр запуска скопирован') } : null,
        diskPath ? { text: 'Скопировать каталог на диске', action: () => copyText(diskPath, 'Каталог на диске скопирован') } : null,
      ].filter(Boolean);
    },
    toolbar: [
      el('button', {
        class: 'btn',
        title: 'Перечитать адреса хранилищ из источника (CSV / папка)',
        onclick: () => loadRepositories(true),
      }, icon('refresh'), 'Обновить'),
    ],
  });

  const meta = el('span', { class: 'section-meta' });
  const source = el('span', { class: 'repo-source-label' });
  const sourceDate = el('time', { class: 'repo-source-date' });
  const note = el('span', { class: 'section-note repo-source', 'aria-live': 'polite' }, source, sourceDate);
  const block = sectionBlock({
    title: 'Хранилища конфигураций 1С',
    meta,
    note,
    body: grid.element,
  });

  block.classList.add('repository-section');
  return { element: block, grid, meta, note, source, sourceDate, filterSelect };
}

function updateRepoFilterOptions(select, report) {
  if (!select || !report) return;
  const currentVal = select.value;
  const ports = new Map();
  for (const repo of httpsRepositoryItems(report)) {
    if (repo.port) ports.set(repo.port, (ports.get(repo.port) || 0) + 1);
  }
  select.replaceChildren(el('option', { value: 'ALL' }, 'Все порты'));
  for (const [port, count] of [...ports].sort(([a], [b]) => a - b)) {
    select.appendChild(el('option', { value: String(port) }, `Порт ${port} · ${count}`));
  }
  if ([...select.options].some(o => o.value === currentVal)) {
    select.value = currentVal;
  } else {
    repoPortFilter = 0;
  }
}

function repositoriesView() {
  if (!state.repositoriesView) state.repositoriesView = createRepositoriesView();
  return state.repositoriesView;
}

function renderRepositories() {
  const view = repositoriesView();
  const report = state.repositories;
  if (report) updateRepoFilterOptions(view.filterSelect, report);
  const allItems = httpsRepositoryItems(report);
  const filtered = allItems.filter(item => {
    if (repoPortFilter && item.port !== repoPortFilter) return false;
    return true;
  });

  view.grid.setRows(filtered);
  const withoutHttps = (report?.items?.length || 0) - allItems.length;
  view.meta.textContent = [
    allItems.length ? `${filtered.length} из ${allItems.length}` : '',
    withoutHttps ? `без HTTPS: ${withoutHttps}` : '',
  ].filter(Boolean).join(' · ');
  const error = state.repositoriesError;
  view.source.textContent = error ? 'Ошибка обновления'
    : !report ? 'Загрузка…'
    : !report.enabled ? 'Загрузка отключена'
    : report.serverStatus;
  view.sourceDate.textContent = report?.sourceUpdatedAt ? fmtDate(report.sourceUpdatedAt) : '';
  view.sourceDate.dateTime = report?.sourceUpdatedAt || '';
  view.sourceDate.hidden = !report?.sourceUpdatedAt;
  view.note.title = error || report?.sourcePath || '';
  view.note.classList.toggle('error', Boolean(error || report?.warning));
  view.note.classList.toggle('snapshot', report?.sourceKind === 'snapshot');
}

function showRepositories() {
  state.refreshCurrent = () => loadRepositories(true);
  setBreadcrumbs();
  setContent(repositoriesView().element);
  renderMetrics();
  renderNav();
  renderRepositories();
  loadRepositories(true);
}

function repositoriesTile() {
  const report = state.repositories;
  if (!report?.enabled) return null;
  const count = httpsRepositoryItems(report).length;
  const sub = !report.loadedAt ? 'загрузка…' : `адресов: ${count}`;
  return metricTile('Хранилища 1С', String(count), sub, {
    title: 'HTTPS-адреса хранилищ конфигураций',
    onClick: () => openView('repositories'),
  });
}

function homeGrid(view) {
  if (!state.homeGrids[view]) state.homeGrids[view] = createHomeGrid(view);
  return state.homeGrids[view];
}

function metricTile(label, value, sub, { subClass = '', valueClass = '', onClick = null, title = '' } = {}) {
  const tile = el('div', { class: `metric-tile${onClick ? ' interactive' : ''}`, title },
    el('div', { class: 'metric-label' }, label),
    el('div', { class: `metric-value ${valueClass}` }, value),
    el('div', { class: `metric-sub ${subClass}` }, sub));
  if (onClick) tile.addEventListener('click', onClick);
  return tile;
}

function canOpenView(view) {
  if (view === 'registry') return !!state.me.isSuperAdmin;
  if (view === 'keys') return state.me.isSuperAdmin || !!state.me.canViewLicenses;
  if (view === 'repositories') return state.me.isSuperAdmin || !!state.me.canViewRepositories;
  return true;
}

function openView(view) {
  if (!canOpenView(view)) return;
  recordView(view);
  state.view = view;
  state.selected = null;
  saveTreeState();
  showSelection();
}

/** Плитка ключей защиты: сколько серверов в норме; при ошибках — красная подпись. */
function keysTile() {
  const report = state.keys;
  if (!report?.enabled) return null;
  const hosts = report.hosts;
  const errors = hosts.filter(h => h.health === 'Error').length;
  const warnings = hosts.filter(h => h.health === 'Warn').length;
  const sub = !report.checkedAt ? 'идёт опрос…' : errors ? `ошибок: ${errors}${warnings ? `, внимание: ${warnings}` : ''}` : warnings ? `внимание: ${warnings}` : 'все в норме';
  return metricTile('Лицензии', report.checkedAt ? `${hosts.length - errors - warnings} / ${hosts.length}` : '—', sub, {
    subClass: errors ? 'error' : warnings ? 'warn' : 'accent',
    title: 'Серверы ключей в норме / всего: службы HASP, СЛК, Guardant и мониторы лицензий',
    onClick: () => openView('keys'),
  });
}

function renderMetrics() {
  const nodes = state.tree;
  const unavailable = nodes.filter(n => n.error).length;
  const clusters = allClusters();
  const envCounts = new Map();
  for (const { node } of clusters) {
    const env = envOf(node).toUpperCase() || '—';
    envCounts.set(env, (envCounts.get(env) || 0) + 1);
  }
  const loaded = clusters.filter(x => state.infobases.has(x.key));
  const emptyClusters = loaded.filter(x => state.infobases.get(x.key).length === 0);
  const infobaseCount = loaded.reduce((sum, x) => sum + state.infobases.get(x.key).length, 0);
  const denied = clusters.filter(x => state.infobaseErrors.has(x.key)).length;

  const envSummary = [...envCounts.entries()].sort(([a], [b]) => a.localeCompare(b, 'ru')).map(([env, count]) => `${env}: ${count}`).join(' | ');
  const clusterSub = emptyClusters.length
    ? `пустых: ${emptyClusters.length} (0 баз) · ${envSummary || '—'}`
    : (envSummary || '—');

  const tiles = [
    metricTile('Серверов RAS', String(nodes.length), unavailable ? `недоступно: ${unavailable}` : (nodes.length ? 'все отвечают' : '—'),
      { subClass: unavailable ? 'error' : 'accent', onClick: () => openView('clusters') }),
    metricTile('Кластеров', String(clusters.length), clusterSub,
      {
        subClass: emptyClusters.length ? 'warn' : '',
        title: emptyClusters.length
          ? `Всего кластеров: ${clusters.length}. Пустых: ${emptyClusters.length}. Щелчок — отфильтровать пустые кластеры`
          : 'Все кластеры',
        onClick: () => {
          if (emptyClusters.length) {
            storage.set('home-clusters:filter', 'empty');
          }
          openView('clusters');
        }
      }),
    metricTile('Информационных баз', loaded.length ? String(infobaseCount) : '—',
      state.infobasesLoading ? 'загрузка…' : `из ${loaded.length} кластеров${denied ? `, без доступа: ${denied}` : ''}`,
      { subClass: denied ? 'warn' : '', onClick: () => openView('infobases') }),
    keysTile(),
    repositoriesTile(),
  ].filter(Boolean);

  if (state.me.isSuperAdmin && state.discovery) {
    const d = state.discovery;
    const report = d.report;
    const errors = report ? report.hosts.filter(h => h.status === 'Error').length : 0;
    const value = state.discoveryBusy || d.isRunning ? 'идёт опрос…' : (d.enabled && d.hosts ? `каждые ${d.intervalMinutes} мин` : (d.hosts ? 'выключено' : 'нет хостов'));
    const sub = report ? `${fmtDate(report.finishedAt)} · +${report.added}${errors ? ` · ошибок: ${errors}` : ''}` : `хостов в appsettings: ${d.hosts}`;
    tiles.push(metricTile('Обнаружение', value, sub, {
      valueClass: 'small',
      subClass: errors ? 'error' : '',
      title: 'Отчёт последнего обнаружения серверов',
      onClick: () => showDiscoveryReport(report),
    }));
  } else {
    const at = state.treeLoadedAt ? fmtDate(state.treeLoadedAt) : '';
    tiles.push(metricTile('Опрос RAS', at ? at.slice(-8) : '—', at ? at.slice(0, 10) : 'ещё не выполнялся', { valueClass: 'small' }));
  }
  $('#metricsStrip').replaceChildren(...tiles);

  const keyHosts = state.keys?.hosts || [];
  const keyErrors = keyHosts.filter(h => h.health === 'Error').length;
  const repoItems = httpsRepositoryItems();
  const counts = {
    clusters: clusters.length,
    infobases: loaded.length ? infobaseCount : null,
    keys: keyHosts.length || null,
    repositories: repoItems.length || null,
    registry: state.registry?.length ?? null,
  };
  document.querySelectorAll('.view-tab-btn').forEach(button => {
    button.classList.toggle('hidden', !canOpenView(button.dataset.view));
    const active = button.dataset.view === state.view;
    button.classList.toggle('active', active);
    if (active) button.setAttribute('aria-current', state.selected ? 'location' : 'page');
    else button.removeAttribute('aria-current');
    const count = button.querySelector('.view-tab-count');
    if (count) count.textContent = counts[button.dataset.view] ?? '';
  });
}

function renderHome() {
  if (state.view === 'audit') return;
  if (state.view === 'problems') return;
  if (!canOpenView(state.view)) return;
  if (state.view === 'keys') {
    renderKeys();
    return;
  }
  if (state.view === 'repositories') {
    renderRepositories();
    return;
  }
  if (!state.tree.length && state.view !== 'registry') return;
  const grid = homeGrid(state.view);
  const box = grid.element.querySelector('.env-select');
  if (box) fillEnvSelect(box);
  if (state.view === 'registry') grid.setRows(registryRows());
  else if (state.view === 'clusters') {
    grid.setRows(clusterRows());
    updateClusterFilterCounts(grid.element);
  }
  else if (state.view === 'infobases') grid.setRows(infobaseRows());
}

function renderOverview() {
  renderMetrics();
  renderNav();
  if (!state.selected) renderHome();
}

function showHome() {
  if (state.view === 'audit') return openAudit();
  if (!canOpenView(state.view)) state.view = 'clusters';
  if (state.view === 'problems') return showGlobalProblems();
  if (state.view === 'keys') {
    showKeys();
    return;
  }
  if (state.view === 'repositories') {
    showRepositories();
    return;
  }
  state.refreshCurrent = HOME_REFRESH[state.view] || null;
  setBreadcrumbs();
  if (!state.tree.length && state.view !== 'registry') {
    if (!state.treeLoadedAt) {
      setContent(el('div', { class: 'skeleton' },
        el('div', { class: 'skeleton-row' }),
        el('div', { class: 'skeleton-row' }),
        el('div', { class: 'skeleton-row' }),
        el('div', { class: 'skeleton-row' }),
        el('div', { class: 'skeleton-row' }),
        el('div', { class: 'skeleton-row' })
      ));
      return;
    }
    setContent(el('div', { class: 'empty-state' },
      el('div', {}, state.me.isSuperAdmin
        ? 'Серверы не добавлены. Консоль находит серверы RAS на хостах из Console:Discovery:Servers в appsettings.json; сервер можно добавить и вручную на вкладке «Серверы RAS».'
        : 'Нет доступных серверов. Доступ выдаёт администратор консоли (группы в appsettings.json).'),
      state.me.isSuperAdmin ? el('div', { class: 'card-actions centered' },
        el('button', { class: 'btn btn-accent', onclick: runDiscovery }, 'Обнаружить серверы'),
        el('button', { class: 'btn', onclick: () => openView('registry') }, 'Серверы RAS')) : null));
    renderMetrics();
    return;
  }
  setContent(homeGrid(state.view).element);
  renderOverview();
  if (state.view === 'infobases') loadAllInfobases();
  if (state.view === 'registry') loadRegistry();
}

async function loadTree() {
  state.treeLoadFailed = false;
  setStatus('Опрос серверов…');
  try {
    state.tree = await api('GET', '/api/tree');
    state.treeLoadedAt = new Date().toISOString();
    const known = new Set(allClusters().map(x => x.key));
    for (const map of [state.infobases, state.infobaseErrors]) for (const key of [...map.keys()]) if (!known.has(key)) map.delete(key);
    const unavailable = state.tree.filter(n => n.error).length;
    setStatus(`Серверов: ${state.tree.length}${unavailable ? `, недоступно: ${unavailable}` : ''}. Обновлено ${fmtDate(state.treeLoadedAt)}`, unavailable ? 'error' : 'ok');
    renderOverview();
    if (state.selected) {
      await showSelection();
      revealNavSelection(state.selected);
      scrollNavSelectionIntoView();
    } else {
      showHome();
      syncHash(true);
    }
    loadAllInfobases();
  } catch (e) {
    state.treeLoadFailed = true;
    if (!state.selected && state.view === 'problems' && !state.treeLoadedAt) showGlobalProblems();
    setStatus('Ошибка опроса серверов', 'error');
    toast(e.message, 'error');
  }
}

// ---------- Обнаружение серверов ----------

async function loadDiscovery() {
  if (!state.me.isSuperAdmin) return;
  try {
    state.discovery = await api('GET', '/api/discovery');
    renderMetrics();
    // Фоновое обнаружение после запуска службы: дождаться окончания и перечитать серверы.
    if (state.discovery.isRunning && !state.discoveryWatch) {
      state.discoveryWatch = setTimeout(async () => {
        state.discoveryWatch = null;
        await loadDiscovery();
        if (!state.discovery?.isRunning) await loadTree();
      }, 5000);
    }
  } catch {
    // Сведения об обнаружении необязательны для работы консоли.
  }
}

async function runDiscovery() {
  if (state.discoveryBusy) {
    toast('Обнаружение уже выполняется');
    return;
  }
  state.discoveryBusy = true;
  renderMetrics();
  setStatus('Обнаружение серверов RAS на хостах из appsettings.json…');
  try {
    const report = await api('POST', '/api/discovery/run');
    state.discovery = { ...(state.discovery || {}), isRunning: false, report };
    toast(report.error || `Обнаружение: добавлено серверов ${report.added}, обновлено ${report.updated}`, report.error ? 'error' : 'ok');
    await loadTree();
    showDiscoveryReport(report);
  } catch (e) {
    setStatus('Ошибка обнаружения', 'error');
    toast(e.message, 'error');
  } finally {
    state.discoveryBusy = false;
    renderMetrics();
  }
}

function showDiscoveryReport(report) {
  if (!report) {
    toast('Обнаружение ещё не выполнялось');
    return;
  }
  const ports = v => (v || []).join(', ');
  const grid = new DataGrid({
    id: 'discovery-report',
    rowKey: r => r.host,
    title: r => `Хост ${r.host}`,
    columns: [
      { key: 'environment', title: 'Среда' },
      { key: 'host', title: 'Хост' },
      { key: 'method', title: 'Способ' },
      { key: 'rasPorts', title: 'Порты RAS', fmt: ports },
      { key: 'agentPorts', title: 'Порты агентов', fmt: ports },
      { key: 'status', title: 'Статус', fmt: v => DISCOVERY_STATUS[v] || v, cls: r => ({ Ok: 'cell-ok', Warning: 'cell-warn', Error: 'cell-error' }[r.status] || '') },
      { key: 'message', title: 'Сообщение' },
    ],
  });
  grid.setRows(report.hosts);
  const errors = report.hosts.filter(h => h.status === 'Error').length;
  openModal({
    title: 'Обнаружение серверов RAS',
    wide: true,
    body: [
      el('div', { class: 'modal-note' },
        `${fmtDate(report.startedAt)} — ${fmtDate(report.finishedAt)}. Хостов: ${report.hosts.length}, с ошибками: ${errors}. `
        + `Добавлено серверов: ${report.added}, обновлено: ${report.updated}. Службы читаются через WMI от учётной записи службы консоли, при отказе на портах проверяется ответ RAS. `
        + 'Удалённые из реестра найденные серверы больше не добавляются, пока их не добавят вручную.'),
      report.error ? el('div', { class: 'modal-note modal-note-error' }, report.error) : null,
      el('div', { class: 'modal-grid' }, grid.element),
    ],
    buttons: [
      { text: 'Закрыть' },
      { text: 'Запустить снова', cls: 'btn-accent', onClick: () => { runDiscovery(); return true; } },
    ],
  });
}

// ---------- Дерево подключений (как в ПУСК): среда → сервер → кластер → базы и разделы ----------

const navExpanded = new Set(storage.get('nav:expanded', []));

function toggleNav(id, open = !navExpanded.has(id)) {
  if (open) navExpanded.add(id); else navExpanded.delete(id);
  storage.set('nav:expanded', [...navExpanded]);
}

function isNavSelected(sel) {
  const s = state.selected;
  if (!s || s.type !== sel.type) return false;
  if (String(s.serverKey || '').toLowerCase() !== String(sel.serverKey || '').toLowerCase()) return false;
  if (sel.type === 'server') return true;
  if (String(s.clusterId || '').toLowerCase() !== String(sel.clusterId || '').toLowerCase()) return false;
  if (sel.type === 'infobase') {
    return String(s.infobaseId || '').toLowerCase() === String(sel.infobaseId || '').toLowerCase();
  }
  if (!sel.section) {
    return !s.section;
  }
  return s.section === sel.section;
}

/** Список баз одного кластера по раскрытию узла: пользователь сам открыл узел, поэтому окно учётных данных допустимо. */
const navInfobaseAccess = new Map();

function updateNavInfobaseAccess(ctx, info) {
  if (!info || (typeof info.sessionsDeny !== 'boolean' && typeof info.scheduledJobsDeny !== 'boolean')) return;
  const key = cacheKey(ctx.serverKey, ctx.clusterId);
  const known = navInfobaseAccess.get(key) || new Map();
  navInfobaseAccess.set(key, known);
  const row = state.infobases.get(key)?.find(base => base.id === ctx.infobaseId);
  const previous = known.get(ctx.infobaseId) || row;
  const access = {
    sessionsDeny: info.sessionsDeny ?? previous?.sessionsDeny,
    scheduledJobsDeny: info.scheduledJobsDeny ?? previous?.scheduledJobsDeny,
  };
  known.set(ctx.infobaseId, access);
  if (row && (row.sessionsDeny !== access.sessionsDeny || row.scheduledJobsDeny !== access.scheduledJobsDeny)) {
    Object.assign(row, access);
    renderNav();
  }
}

async function loadNavInfobases(serverKey, clusterId) {
  const key = cacheKey(serverKey, clusterId);
  try {
    const bases = await api('GET', `${clusterUrl(serverKey, clusterId)}/infobases`, undefined, { serverKey, clusterId });
    const known = navInfobaseAccess.get(key);
    for (const base of bases) {
      const access = known?.get(base.id);
      if (!access) continue;
      base.sessionsDeny ??= access.sessionsDeny;
      base.scheduledJobsDeny ??= access.scheduledJobsDeny;
    }
    state.infobases.set(key, bases);
    state.infobaseErrors.delete(key);
  } catch (e) {
    state.infobaseErrors.set(key, e.message);
  }
  if (state.selected && state.selected.type === 'infobase'
      && String(state.selected.serverKey || '').toLowerCase() === String(serverKey || '').toLowerCase()
      && String(state.selected.clusterId || '').toLowerCase() === String(clusterId || '').toLowerCase()) {
    state.shouldScrollNavSelection = true;
  }
  renderOverview();
}

/** Раскрывает ветки дерева до выбранного элемента (среда -> сервер -> кластер -> базы). */
function revealNavSelection(s) {
  if (!s || !s.serverKey) return;
  const node = findServer(s.serverKey);
  if (!node) return;
  const serverKey = node.server.key;
  const env = envOf(node) || 'Без группы';
  navExpanded.add(`env|${env}`);
  navExpanded.add(`srv|${serverKey}`);
  if (s.clusterId) {
    const cluster = findCluster(serverKey, s.clusterId);
    const clusterId = cluster ? cluster.id : s.clusterId;
    const key = cacheKey(serverKey, clusterId);
    navExpanded.add(`cl|${key}`);
    if (s.type === 'infobase') {
      navExpanded.add(`ibs|${key}`);
      if (!state.infobases.has(key) && !state.infobaseErrors.has(key)) {
        loadNavInfobases(serverKey, clusterId);
      }
    }
  }
  storage.set('nav:expanded', [...navExpanded]);
}

function scrollNavSelectionIntoView() {
  requestAnimationFrame(() => {
    const tree = $('#navTree');
    const selectedEl = tree?.querySelector('.nav-row.selected');
    if (selectedEl) {
      selectedEl.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }
  });
}

function navNode({ id, label, sublabel = '', meta = '', badges = null, cls = '', selection = null, children = null, onExpand = null, title = '', ico = null, onContextMenu = null }) {
  const expandable = children !== null;
  const open = expandable && (navFilterText() ? true : navExpanded.has(id));
  const hasSub = Boolean(sublabel);

  const labelEl = hasSub
    ? el('div', { class: 'nav-text-col' },
        el('span', { class: 'nav-label nav-label-main' }, label),
        el('span', { class: 'nav-label-sub' }, sublabel))
    : el('span', { class: 'nav-label' }, label);

  const toggle = () => {
    if (!expandable) return;
    toggleNav(id);
    if (!open && onExpand) onExpand();
    renderNav();
  };

  const openRow = () => {
    if (selection) select(selection);
    else toggle();
  };

  const row = el('div', {
    tabindex: 0,
    role: 'button',
    'aria-haspopup': 'menu',
    'aria-expanded': expandable ? String(open) : null,
    class: `nav-row ${cls}${hasSub ? ' has-sub' : ''}${selection && isNavSelected(selection) ? ' selected' : ''}`,
    title: title || (typeof label === 'string' ? label : ''),
    onclick: openRow,
    onkeydown: e => {
      if (e.key === 'Enter' || e.key === ' ') {
        e.preventDefault();
        e.stopPropagation();
        openRow();
      }
    },
    ondblclick: e => {
      if (expandable) {
        e.preventDefault();
        e.stopPropagation();
        toggle();
      }
    },
    oncontextmenu: e => {
      e.stopPropagation();
      const items = onContextMenu ? onContextMenu() : [];
      if (selection && !onContextMenu) items.push({ text: 'Открыть', action: openRow });
      if (expandable && !navFilterText()) {
        items.push({ text: open ? 'Свернуть' : 'Развернуть', action: toggle });
      }
      items.push({ text: 'Копировать название', action: () => copyText(label, 'Название скопировано') });
      openContextMenuAtEvent(e, items, e.currentTarget);
    },
  },
  el('span', {
    class: `nav-caret${expandable ? '' : ' empty'}${open ? ' open' : ''}`,
    onclick: e => {
      if (!expandable) return;
      e.stopPropagation();
      toggle();
    },
  }, expandable ? icon('chevron-right') : ''),
  ico ? icon(ico, 'nav-ico') : null,
  labelEl,
  badges && badges.length ? el('span', { class: 'nav-badges' }, ...badges) : null,
  meta && (meta instanceof Node || (typeof meta === 'string' && meta.length !== 0)) ? el('span', { class: 'nav-meta' }, meta) : null);
  const kids = open && children ? (typeof children === 'function' ? children() : children) : [];
  return el('div', { class: 'nav-node' }, row, kids.length ? el('div', { class: 'nav-children' }, kids) : null);
}

function navFilterText() {
  return ($('#navFilter')?.value || '').trim().toLowerCase();
}

function clusterPortLabel(port) {
  return Number.isInteger(port) && port > 0 ? String(port) : '';
}

function clusterAddress(cluster) {
  const host = cluster.host?.trim() || '';
  const port = clusterPortLabel(cluster.port) ? cluster.port : '';
  if (!host) return String(port);
  if (!port) return host;
  const address = host.includes(':') && !host.startsWith('[') ? '[' + host + ']' : host;
  return address + ':' + port;
}

function clusterPorts(node) {
  return [...new Set(node.clusters.map(cluster => cluster.port).filter(clusterPortLabel))].sort((a, b) => a - b);
}

function renderNav() {
  const tree = $('#navTree');
  if (!tree) return;
  const prevScrollTop = tree.scrollTop;
  const prevScrollLeft = tree.scrollLeft;
  const q = navFilterText();
  const hit = (...texts) => !q || texts.some(t => String(t || '').toLowerCase().includes(q));

  const clusterNode = (node, cluster, parentHit) => {
    const serverKey = node.server.key;
    const key = cacheKey(serverKey, cluster.id);
    const bases = state.infobases.get(key);
    const error = state.infobaseErrors.get(key);
    const endpoint = clusterAddress(cluster);
    const clusterHit = parentHit || hit(cluster.name, cluster.alias, endpoint, clusterPortLabel(cluster.port));
    const basesShown = (bases || []).filter(ib => clusterHit || hit(ib.name, ib.description));
    if (!clusterHit && !basesShown.length) return null;
    const baseNodes = () => (bases
      ? basesShown.map(ib => {
        const badges = [];
        if (ib.sessionsDeny === true) {
          badges.push(el('span', { class: 'nav-lock-badge nav-lock-sessions', title: 'Сеансы заблокированы' }, icon('lock', 'nav-mini-ico')));
        }
        if (ib.scheduledJobsDeny === true) {
          badges.push(el('span', { class: 'nav-lock-badge nav-lock-jobs', title: 'Регламентные задания запрещены' }, icon('schedule', 'nav-mini-ico')));
        }
        const lockNote = [
          ib.sessionsDeny === true ? 'Сеансы заблокированы' : null,
          ib.scheduledJobsDeny === true ? 'Регламентные задания запрещены' : null,
        ].filter(Boolean).join(' · ');
        const tooltip = [ib.name, ib.description, lockNote].filter(Boolean).join(' — ');

        return navNode({
          id: `ib|${key}|${ib.id}`,
          label: ib.name,
          title: tooltip,
          cls: `nav-infobase${ib.sessionsDeny || ib.scheduledJobsDeny ? ' nav-infobase-locked' : ''}`,
          ico: 'database',
          badges,
          onContextMenu: () => {
            const ctx = { serverKey, clusterId: cluster.id, infobaseId: ib.id, infobaseName: ib.name };
            return [
              { text: 'Открыть', action: () => select({ type: 'infobase', ...ctx }) },
              { text: 'Удалить базу…', danger: true, hidden: !canOn(ctx, 'Admin'), action: () => dropInfobase(ctx, ib) },
            ];
          },
          selection: { type: 'infobase', serverKey, clusterId: cluster.id, infobaseId: ib.id, infobaseName: ib.name },
        });
      })
      : [el('div', { class: 'nav-note' }, error || 'Загрузка…')]);
    const basesFolder = navNode({
      id: `ibs|${key}`,
      label: 'Информационные базы',
      ico: 'database',
      meta: bases ? String(bases.length) : '',
      cls: error && !bases ? 'nav-error' : '',
      title: error || 'Информационные базы кластера; щелчок открывает таблицу, двойной щелчок или стрелка раскрывает список в дереве',
      selection: { type: 'cluster', serverKey, clusterId: cluster.id, section: 'infobases' },
      children: baseNodes,
      onExpand: () => { if (!bases) loadNavInfobases(serverKey, cluster.id); },
    });
    const clusterLabel = cluster.alias || cluster.name;
    const isKnownEmpty = bases && bases.length === 0;
    const clusterMeta = isKnownEmpty ? '0' : '';
    const clusterSub = [cluster.alias && 'Имя 1С: ' + cluster.name, endpoint].filter(Boolean).join(' · ');

    const clusterContextMenu = () => [
        { text: 'Открыть кластер', action: () => select({ type: 'cluster', serverKey, clusterId: cluster.id }) },
        { text: 'Информационные базы', action: () => select({ type: 'cluster', serverKey, clusterId: cluster.id, section: 'infobases' }) },
        { text: 'Сеансы', hidden: cluster.infobasesOnly, action: () => select({ type: 'cluster', serverKey, clusterId: cluster.id, section: 'sessions' }) },
        '-',
        { text: 'Удалить кластер…', danger: true, hidden: !state.me.isSuperAdmin, action: () => confirmDeleteCluster(serverKey, cluster, bases ? bases.length : null) }
    ];

    return navNode({
      id: `cl|${key}`,
      label: clusterLabel,
      sublabel: clusterSub,
      meta: clusterMeta,
      title: [isKnownEmpty ? 'Пустой кластер (0 баз)' : '', clusterLabel, clusterSub].filter(Boolean).join(' · '),
      cls: `nav-cluster${isKnownEmpty ? ' nav-cluster-empty' : ''}`,
      ico: 'cluster',
      selection: { type: 'cluster', serverKey, clusterId: cluster.id },
      children: basesFolder ? () => [basesFolder] : null,
      onExpand: () => { if (!bases && !error) loadNavInfobases(serverKey, cluster.id); },
      onContextMenu: clusterContextMenu,
    });
  };

  const serverNode = (node, envHit) => {
    if (state.hideOffline && node.error) return null;
    const address = node.server.key;
    const description = node.server.description?.trim();
    const customName = description && description.toLowerCase() !== address.toLowerCase() ? description : '';
    const serverLabel = serverTitle(node);
    const ras = 'RAS ' + (node.server.port ?? address);
    const serverSub = [customName ? 'RAS ' + address : 'Сервер RAS', 'Кластеров: ' + node.clusters.length].join(' · ');
    // По адресу RAS или описанию показываем весь сервер, по адресу 1С — совпавшие кластеры.
    const serverHit = envHit || hit(address, customName, ras);
    const clusterNodes = () => node.clusters.map(c => clusterNode(node, c, serverHit)).filter(Boolean);
    const matchedClusters = serverHit ? null : clusterNodes();
    if (matchedClusters && !matchedClusters.length) return null;

    return navNode({
      id: `srv|${node.server.key}`,
      label: serverLabel,
      sublabel: serverSub,
      meta: node.error ? el('span', { class: 'badge-offline' }, 'Нет связи') : '',
      cls: `nav-server${node.error ? ' nav-error' : ''}`,
      ico: 'server',
      title: [customName, `RAS ${address}`, node.clusters.map(c => (c.alias || c.name) + ' · ' + clusterAddress(c)).join(', '), node.agentVersion, node.error].filter(Boolean).join(' · '),
      selection: { type: 'server', serverKey: node.server.key },
      onContextMenu: () => [
        { text: 'Перезапустить службу 1С…', hidden: !canOn({serverKey: address}, 'Viewer'), action: () => restartDialog(address) },
        { text: 'Подписать подключение…', hidden: !state.me.isSuperAdmin, action: () => editServerEntry(node.server) },
        { text: 'Открыть сервер', action: () => select({ type: 'server', serverKey: address }) },
        { text: 'Копировать адрес RAS', action: () => copyText(address, 'Адрес RAS скопирован') },
      ],
      children: () => {
        const clusters = matchedClusters || clusterNodes();
        return clusters.length ? clusters : [
        el('div', { class: 'nav-row nav-empty', style: 'padding: 4px 12px 4px 28px;' }, el('span', { class: 'nav-label', style: 'color: var(--text-faint); font-size: 11px;' }, node.error ? '(сервер недоступен)' : '(нет кластеров)'))
        ];
      },
    });
  };

  const groups = new Map();
  for (const node of state.tree) {
    const env = envOf(node) || 'Без группы';
    if (!groups.has(env)) groups.set(env, []);
    groups.get(env).push(node);
  }
  const envNodes = [...groups.entries()]
    .sort(([a], [b]) => a.localeCompare(b, 'ru'))
    .map(([env, nodes]) => {
      const envHit = hit(env);
      const available = nodes.filter(node => !state.hideOffline || !node.error)
        .sort((a, b) => compareNaturalRu(serverTitle(a), serverTitle(b)));
      const serverNodes = () => available.map(node => serverNode(node, envHit)).filter(Boolean);
      const matches = q ? serverNodes() : null;
      const count = matches?.length ?? available.length;
      if (!count) return null;
      return navNode({ id: `env|${env}`, label: env, meta: String(count), cls: 'nav-env', children: matches || serverNodes });
    })
    .filter(Boolean);

  tree.replaceChildren(...(envNodes.length
    ? envNodes
    : [el('div', { class: 'nav-note' }, state.tree.length ? 'Ничего не найдено' : 'Серверов нет')]));

  if (state.shouldScrollNavSelection) {
    state.shouldScrollNavSelection = false;
    scrollNavSelectionIntoView();
  } else {
    tree.scrollTop = prevScrollTop;
    tree.scrollLeft = prevScrollLeft;
    if (prevScrollTop > 0 || prevScrollLeft > 0) {
      requestAnimationFrame(() => {
        if (tree) {
          if (tree.scrollTop !== prevScrollTop) tree.scrollTop = prevScrollTop;
          if (tree.scrollLeft !== prevScrollLeft) tree.scrollLeft = prevScrollLeft;
        }
      });
    }
  }
}

// ---------- Навигация ----------

function recordView(view) {
  if (view) api('POST', '/api/audit/views/' + encodeURIComponent(view)).catch(() => {});
}

function select(selection) {
  if (selection) recordView(selection.type);
  state.selected = selection;
  if (selection) {
    state.view = 'clusters';
    storage.set('home:view', 'clusters');
    if (document.body.classList.contains('nav-collapsed')) {
      document.body.classList.remove('nav-collapsed');
      storage.set('nav:collapsed', false);
    }
    const filterInput = $('#navFilter');
    if (filterInput && filterInput.value) {
      filterInput.value = '';
    }
    revealNavSelection(selection);
    state.shouldScrollNavSelection = true;
  }
  saveTreeState();
  renderOverview();
  showSelection();
  if (selection) {
    scrollNavSelectionIntoView();
  }
}

const VIEW_TITLES = { audit: 'Журнал действий', problems: 'Мониторинг', clusters: 'Кластеры', infobases: 'Информационные базы', keys: 'Лицензии', repositories: 'Хранилища 1С', registry: 'Серверы RAS' };

/** Путь к открытому объекту; первый элемент возвращает к таблице обзора. На обзоре строка скрыта. */
function setBreadcrumbs(...parts) {
  const crumbs = $('#breadcrumbs');
  crumbs.replaceChildren();
  crumbs.classList.toggle('hidden', !parts.length);
  if (!parts.length) return;
  const sep = () => el('span', { class: 'material-symbols-outlined sep-icon' }, 'chevron_right');
  crumbs.append(el('a', { href: '#', class: 'crumb-back', title: 'Вернуться к таблице (Alt+←)', onclick: e => { e.preventDefault(); openView(state.view); } },
    icon('arrow-left', 'icon-sm'), VIEW_TITLES[state.view] || 'Обзор'), sep());
  parts.filter(Boolean).forEach((part, i, arr) => {
    const link = typeof part === 'object' && !(part instanceof Node)
      ? el('a', { href: '#', class: 'crumb-link', onclick: e => { e.preventDefault(); select(part.selection); } }, part.text)
      : null;
    crumbs.append(i === arr.length - 1 ? el('b', {}, link ? part.text : part) : link || part);
    if (i < arr.length - 1) crumbs.append(sep());
  });
  crumbs.append(el('button', {
    class: 'btn btn-ghost crumb-share',
    type: 'button',
    title: 'Скопировать ссылку на эту страницу',
    onclick: () => {
      syncHash(true);
      copyText(location.href, 'Ссылка скопирована');
    },
  }, icon('copy', 'icon-sm'), 'Ссылка'));
}

function setContent(...nodes) {
  const content = $('#content');
  const s = state.selected;
  // Кнопки operator-only/admin-only внутри кластера скрываются по роли на этом кластере, а не по общей.
  if (s && (s.type === 'cluster' || s.type === 'infobase') && s.clusterId) content.dataset.clusterRole = clusterRole(s.serverKey, s.clusterId, s.infobaseId);
  else delete content.dataset.clusterRole;
  content.replaceChildren(...nodes);
  applyCardCollapse();
}

/** Свойства в карточках кластера и базы сворачиваются щелчком по заголовку или кнопке — таблице остаётся больше места. */
function applyCardCollapse() {
  const collapsed = storage.get('card:collapsed', true) !== false;
  document.querySelectorAll('#content .card').forEach(card => {
    // Плитки сервера короткие и не сворачиваются; сворачиваются только группы параметров.
    card.classList.toggle('collapsed', collapsed && !!card.querySelector('.prop-groups, .props'));
    const container = card.querySelector('.object-header-bottom') || card.querySelector('.object-header-actions') || card.querySelector('.object-actions');
    if (!container || !card.querySelector('.prop-groups, .props')) return;
    let toggle = container.querySelector('.props-toggle');
    if (!toggle) {
      toggle = el('button', {
        type: 'button',
        class: 'btn btn-ghost props-toggle',
        title: 'Параметры показываются над таблицей; выбор запоминается',
      });
      container.append(toggle);
    }
    toggle.textContent = collapsed ? 'Параметры ▾' : 'Скрыть параметры ▴';
  });
}

function toggleCardCollapse() {
  const isCollapsed = storage.get('card:collapsed', true) !== false;
  storage.set('card:collapsed', !isCollapsed);
  applyCardCollapse();
}

const ZOOM_SUPPORTED = typeof CSS !== 'undefined' && CSS.supports('zoom', '0.8');

/** «Авто» — по размеру окна: при масштабе Windows 125–150 % интерфейс иначе не помещается по высоте. */
function autoZoom() {
  if (window.innerWidth <= 650) return 1;
  const fit = Math.min(window.innerHeight / 780, window.innerWidth / 1400);
  return Math.max(0.85, Math.min(1, Math.floor(fit * 20) / 20));
}

function applyZoom() {
  const setting = storage.get('ui:zoom', 'auto');
  const zoom = !ZOOM_SUPPORTED ? 1 : setting === 'auto' ? autoZoom() : Number(setting) || 1;
  document.documentElement.style.setProperty('--ui-zoom', String(zoom));
  const box = $('#uiZoom');
  if (box) box.title = `Масштаб интерфейса: ${Math.round(zoom * 100)} %`;
}

function applyTableScale() {
  const scale = storage.get('ui:tableScale', '1');
  document.documentElement.style.setProperty('--grid-zoom', scale);
  const box = $('#uiTableScale');
  if (box) box.value = String(scale);
}

function applyTableDensity() {
  const density = storage.get('ui:tableDensity', 'normal');
  document.documentElement.dataset.tableDensity = density;
  const box = $('#uiTableDensity');
  if (box) box.value = density;
}

async function showSelection() {
  state.refreshCurrent = null;
  let s = state.selected;
  document.body.classList.toggle('detail-open', !!s);
  renderMetrics();
  if (!s) {
    showHome();
    return;
  }
  if (!state.treeLoadedAt) {
    setContent(el('div', { class: 'skeleton' },
      el('div', { class: 'skeleton-row' }),
      el('div', { class: 'skeleton-row' }),
      el('div', { class: 'skeleton-row' }),
      el('div', { class: 'skeleton-row' }),
      el('div', { class: 'skeleton-row' }),
      el('div', { class: 'skeleton-row' })
    ));
    return;
  }
  const requested = s;
  s = await resolveSelection(s);
  if (state.selected !== requested) return;
  state.selected = s;
  saveTreeState();
  const server = findServer(s?.serverKey);
  if (!server) {
    state.selected = null;
    storage.remove('tree:selected');
    document.body.classList.remove('detail-open');
    if (!location.hash || location.hash === '#' || location.hash === '#/') {
      showHome();
      return;
    }
    setBreadcrumbs('Сервер не найден');
    setContent(el('div', { class: 'empty-state' },
      el('span', { class: 'material-symbols-outlined', style: 'font-size: 44px; color: var(--text-muted); margin-bottom: 12px;' }, 'dns'),
      el('h3', { style: 'margin: 0 0 8px 0; font-size: 16px; font-weight: 600;' }, 'Сервер не найден'),
      el('p', { style: 'margin: 0 0 16px 0; color: var(--text-muted); max-width: 440px; font-size: 13px; line-height: 1.4;' },
        'Запрашиваемый сервер не найден: возможно, он удалён из реестра, offline или недоступен по правам вашей группы.'),
      el('button', {
        class: 'btn btn-primary',
        type: 'button',
        onclick: () => { location.hash = ''; showHome(); }
      }, el('span', { class: 'material-symbols-outlined icon' }, 'hub'), 'Вернуться к списку кластеров')
    ));
    return;
  }
  if (s.type === 'server') showServer(server);
  else if (s.type === 'cluster') showCluster(server, s.clusterId, s.section || 'sessions');
  else if (s.type === 'infobase') {
    if (!s.infobaseId) {
      setBreadcrumbs({ text: serverTitle(server), selection: { type: 'server', serverKey: s.serverKey } }, 'База не найдена');
      setContent(el('div', { class: 'empty-state' },
        el('span', { class: 'material-symbols-outlined', style: 'font-size: 44px; color: var(--text-muted); margin-bottom: 12px;' }, 'database'),
        el('h3', { style: 'margin: 0 0 8px 0; font-size: 16px; font-weight: 600;' }, 'Информационная база не найдена'),
        el('p', { style: 'margin: 0 0 16px 0; color: var(--text-muted); font-size: 13px; line-height: 1.4;' },
          `Информационная база «${s.infobaseName || s.rawInfobase || ''}» не найдена на сервере ${serverTitle(server)}.`),
        el('button', {
          class: 'btn btn-secondary',
          type: 'button',
          onclick: () => select({ type: 'server', serverKey: s.serverKey })
        }, 'Перейти к серверу')
      ));
      return;
    }
    showInfobase(server, s.clusterId, s.infobaseId);
  }
}

function prop(name, value, cls = '') {
  return el('div', { class: 'prop' }, el('span', { class: 'prop-name', title: name }, `${name}:`), el('span', { class: `prop-value ${cls}`, title: String(value ?? '') }, value ?? ''));
}

function moreActionsButton(items) {
  return el('button', {
    class: 'btn btn-ghost object-more-btn',
    title: 'Ещё действия…',
    onclick: e => {
      e.stopPropagation();
      const rect = e.currentTarget.getBoundingClientRect();
      showContextMenu(rect.left, rect.bottom + 4, items);
    },
  }, icon('more_horiz'));
}

/** Шапка карточки объекта: 2-строчная чистая структура (заголовок и действия вверху, бейджи и тумблер параметров внизу). */
function objectHeader({ kind, title, subtitle = '', badges = [], actions = [] }) {
  const top = el('div', { class: 'object-header-top' },
    el('div', { class: 'object-header-info' },
      el('div', { class: 'object-title-row' },
        el('h2', { class: 'object-title-text' }, title),
        kind ? el('span', { class: 'object-kind-badge' }, kind) : null,
      ),
      subtitle ? el('div', { class: 'object-subtitle-text' }, subtitle) : null,
    ),
    actions.filter(Boolean).length ? el('div', { class: 'object-header-actions' }, actions.filter(Boolean)) : null,
  );
  const cleanBadges = badges.filter(Boolean);
  const bottom = el('div', { class: 'object-header-bottom' },
    el('div', { class: 'object-badges-list' }, cleanBadges),
  );
  return el('div', { class: 'object-header-wrapper' }, top, bottom);
}

/** Ключевые показатели крупными плитками: [подпись, значение, тон]. */
function objectStats(items) {
  return el('div', { class: 'object-stats' }, items.filter(Boolean).map(([label, value, tone = '', key = '']) =>
    el('div', { class: `stat${tone ? ` stat-${tone}` : ''}`, dataset: key ? { stat: key } : undefined },
      el('div', { class: 'stat-label' }, label),
      el('div', { class: 'stat-value', title: typeof value === 'object' ? '' : String(value ?? '') }, value === '' || value === null || value === undefined ? '—' : value))));
}

/** Свойства группами; пустое значение — прочерк, чтобы подписи не висели без значений. */
function propGroups(groups) {
  return el('div', { class: 'prop-groups' }, groups.map(({ title, items }) => el('section', { class: 'prop-group' },
    el('div', { class: 'prop-group-title' }, title),
    el('dl', {}, items.filter(Boolean).flatMap(([name, value]) => {
      const empty = value === null || value === undefined || value === '';
      return [
        el('dt', {}, name),
        el('dd', { class: empty ? 'empty' : '', title: empty || typeof value === 'object' ? '' : String(value) }, empty ? '—' : value),
      ];
    })))));
}

const yesNo = (value, onTone = 'ok') => badge(value ? 'Да' : 'Нет', value ? onTone : 'muted');

/** Раздел страницы с заголовком; fit — по высоте содержимого, иначе занимает остаток экрана. */
function sectionBlock({ title, meta = '', note = null, head = null, actions = null, body, fit = false }) {
  const headEl = title ? el('div', { class: 'section-head' },
    el('h3', {}, title),
    meta ? el('span', { class: 'section-meta' }, meta) : null,
    note,
    actions ? el('div', { class: 'section-head-actions', style: 'margin-left: auto; display: flex; align-items: center; gap: 8px;' }, actions) : null
  ) : null;
  const block = el('section', { class: `section-block${fit ? ' fit' : ''}` },
    headEl,
    head,
    body);
  if (title) makeHeightResizable(block, `block:${title}:height`);
  return block;
}

/**
 * Несколько разделов на одной странице без прокрутки вниз: «рядом» (разделитель тянется мышью) или «вкладками».
 * Режим, доля первой панели и открытая вкладка запоминаются по id.
 */
function panelGroup(id, panels, defaultMode = 'side', compactControls = false) {
  let storedMode = storage.get(`group:${id}:mode`, null);
  let mode = storedMode === 'tabs' || storedMode === 'side' ? storedMode : defaultMode;
  let active = Math.min(storage.get(`group:${id}:tab`, 0) || 0, panels.length - 1);
  const wraps = panels.map(p => el('div', { class: 'panel' }, p.element));
  const tabs = panels.map((p, i) => el('button', { class: 'tab', onclick: () => show(i) }, p.title));
  const modeButtons = [['side', '◫ Рядом', 'Разделы рядом, разделитель тянется мышью'], ['tabs', '▭ Вкладками', 'Один раздел на всю ширину']]
    .map(([value, text, title]) => el('button', { class: 'seg-btn', title, onclick: () => setMode(value) }, text));
  const layoutSelect = compactControls ? el('select', {
    class: 'layout-select',
    'aria-label': 'Расположение разделов',
    onchange: e => setMode(e.target.value),
  }, el('option', { value: 'tabs' }, 'Вкладками'), el('option', { value: 'side' }, 'Рядом')) : null;
  const splitter = el('div', { class: 'panel-splitter', title: 'Потяните, чтобы изменить ширину. Двойной щелчок — поровну' });
  const body = el('div', { class: 'panel-body' }, wraps[0], splitter, ...wraps.slice(1));
  const element = el('div', { class: 'panel-group' },
    el('div', { class: 'panel-bar' }, el('div', { class: 'panel-tabs' }, tabs), layoutSelect || el('div', { class: 'seg' }, modeButtons)),
    body);

  const applySplit = fraction => {
    wraps[0].style.flex = fraction ? `0 0 ${(fraction * 100).toFixed(2)}%` : '';
  };
  function render() {
    element.classList.toggle('mode-tabs', mode === 'tabs');
    element.classList.toggle('mode-side', mode === 'side');
    modeButtons.forEach((b, i) => b.classList.toggle('active', (i === 0) === (mode === 'side')));
    if (layoutSelect) layoutSelect.value = mode;
    tabs.forEach((t, i) => {
      t.classList.toggle('active', i === active);
      t.setAttribute('aria-pressed', String(i === active));
    });
    wraps.forEach((w, i) => w.classList.toggle('hidden-panel', mode === 'tabs' && i !== active));
    applySplit(mode === 'side' ? storage.get(`group:${id}:split`, panels[0].split ?? null) : null);
  }
  function show(i) {
    active = i;
    storage.set(`group:${id}:tab`, i);
    render();
  }
  function setMode(value) {
    mode = value;
    storage.set(`group:${id}:mode`, value);
    render();
  }
  splitter.addEventListener('dblclick', () => {
    storage.set(`group:${id}:split`, 0.5);
    render();
  });
  splitter.addEventListener('mousedown', e => {
    if (e.button !== 0) return;
    e.preventDefault();
    const total = body.offsetWidth;
    const start = wraps[0].offsetWidth;
    const startX = e.clientX;
    const zoom = uiZoom();
    let fraction = start / total;
    document.body.classList.add('resizing-col');
    const move = ev => {
      fraction = Math.max(0.15, Math.min(0.85, (start + (ev.clientX - startX) / zoom) / total));
      applySplit(fraction);
    };
    const up = () => {
      document.removeEventListener('mousemove', move);
      document.removeEventListener('mouseup', up);
      document.body.classList.remove('resizing-col');
      storage.set(`group:${id}:split`, fraction);
    };
    document.addEventListener('mousemove', move);
    document.addEventListener('mouseup', up);
  });
  render();
  return { element, show, isTabs: () => mode === 'tabs' };
}

/** Нижняя граница раздела тянется мышью; высота запоминается, двойной щелчок возвращает авто. */
function makeHeightResizable(block, key) {
  const apply = height => {
    block.classList.toggle('sized', !!height);
    block.style.height = height ? `${height}px` : '';
  };
  apply(storage.get(key, null));
  const handle = el('div', { class: 'block-resizer', title: 'Потяните, чтобы изменить высоту. Двойной щелчок — по умолчанию' });
  handle.addEventListener('dblclick', () => {
    storage.set(key, null);
    apply(null);
  });
  handle.addEventListener('mousedown', e => {
    if (e.button !== 0) return;
    e.preventDefault();
    const startY = e.clientY;
    const start = block.offsetHeight;
    const zoom = uiZoom();
    document.body.classList.add('resizing-row');
    let height = start;
    const move = ev => {
      height = Math.max(160, Math.round(start + (ev.clientY - startY) / zoom));
      apply(height);
    };
    const up = () => {
      document.removeEventListener('mousemove', move);
      document.removeEventListener('mouseup', up);
      document.body.classList.remove('resizing-row');
      storage.set(key, height);
    };
    document.addEventListener('mousemove', move);
    document.addEventListener('mouseup', up);
  });
  block.append(handle);
}

/** Ширина дерева «Подключения»: правая граница тянется мышью. */
function initNavResizer() {
  const workspace = $('.workspace');
  const apply = width => workspace.style.setProperty('--nav-width', width ? `${width}px` : '');
  apply(storage.get('nav:width', null));
  const handle = el('div', { class: 'nav-resizer', title: 'Потяните, чтобы изменить ширину. Двойной щелчок — по умолчанию' });
  handle.addEventListener('dblclick', () => {
    storage.set('nav:width', null);
    apply(null);
  });
  handle.addEventListener('mousedown', e => {
    if (e.button !== 0 || document.body.classList.contains('nav-collapsed')) return;
    e.preventDefault();
    const startX = e.clientX;
    const start = $('.nav-panel').offsetWidth;
    const zoom = uiZoom();
    document.body.classList.add('resizing-col');
    let width = start;
    const move = ev => {
      width = Math.max(180, Math.min(720, Math.round(start + (ev.clientX - startX) / zoom)));
      apply(width);
    };
    const up = () => {
      document.removeEventListener('mousemove', move);
      document.removeEventListener('mouseup', up);
      document.body.classList.remove('resizing-col');
      storage.set('nav:width', width);
    };
    document.addEventListener('mousemove', move);
    document.addEventListener('mouseup', up);
  });
  $('.nav-panel').append(handle);
}

// ---------- Сервер ----------

function showServer(node) {
  const serverKey = node.server.key;
  const title = serverTitle(node);
  setBreadcrumbs(title);

  const refresh = async () => {
    const fresh = await api('GET', `/api/servers/${encodeURIComponent(serverKey)}/node`);
    if (!card.isConnected) return;
    Object.assign(node, fresh);
    renderOverview();
    showServer(node);
  };
  const menu = [
    !node.error && { text: 'Обновить сервер RAS', action: () => runRefresh() },
    state.me.isSuperAdmin && { text: 'Изменить подключение…', action: () => editServerEntry(node.server) },
    canOn({ serverKey }, 'Admin') && {
      text: 'Учётные данные агента…',
      action: () => askCredentials('Agent', { serverKey }, 'Учётные данные нужны для изменения свойств кластеров.'),
    },
  ].filter(Boolean);

  const ports = clusterPorts(node);
  const fact = (label, value) => el('div', {}, el('dt', {}, label), el('dd', { class: 'mono' }, value));
  const version = el('span', {}, node.agentVersion || '—');
  const card = el('section', { class: 'card object-card server-summary' },
    el('div', { class: 'server-title-row' },
      el('div', { class: 'server-identity' },
        el('span', { class: 'server-kind' }, 'Сервер RAS'),
        el('h1', {}, title)),
      el('div', { class: 'server-title-actions' },
        envOf(node) ? badge(envOf(node), envTone(envOf(node))) : null,
        node.error ? badge('Нет связи', 'error') : badge('На связи', 'ok'),
        menu.length ? actionsMenu('Действия с сервером', menu) : null)),
    el('dl', { class: 'server-facts' },
      fact('Адрес RAS', serverKey),
      fact(ports.length > 1 ? 'Адреса кластеров' : 'Адрес кластера', [...new Set(node.clusters.map(clusterAddress).filter(Boolean))].join(', ') || '—'),
      fact('Платформа 1С', version)),
    node.error ? el('div', { class: 'server-offline-banner' },
      el('div', { class: 'server-offline-icon' }, icon('radar')),
      el('div', { class: 'server-offline-content' },
        el('h4', {}, 'Подключение к RAS не удалось'),
        el('p', {}, 'Проверьте, запущена ли служба ras.exe и доступен ли порт агента.'),
        el('div', { class: 'server-offline-tech' }, el('code', {}, node.error)),
        el('div', { class: 'server-offline-actions' },
          el('button', { type: 'button', class: 'btn btn-primary', onclick: () => runRefresh() }, 'Повторить подключение'))))
      : null);

  state.refreshCurrent = refresh;
  if (node.error) { setContent(card); return; }
  const clusters = buildServerClustersView(node, () => { if (card.isConnected) showServer(node); });
  setContent(card, clusters.element);
}

function buildServerClustersView(node, onRefresh) {
  const serverKey = node.server.key;
  let viewMode = storage.get('server:clusters:view', 'cards') === 'table' ? 'table' : 'cards';
  let cards;
  const contentArea = el('div', { class: 'server-clusters-content' });

  const grid = new DataGrid({
    id: 'server-clusters',
    rowKey: r => r.id,
    columns: [
      { key: 'name', title: 'Кластер', main: true, render: (r, text) => r.alias ? el('span', {}, el('b', {}, r.alias), el('span', { class: 'text-faint', style: 'margin-left: 6px; font-size: 11px;' }, `(${text})`)) : text },
      { key: 'alias', title: 'Второе имя (алиас)', get: r => r.alias || '', hidden: true },
      { key: 'host', title: 'Компьютер' },
      { key: 'port', title: 'Порт', num: true, fmt: v => String(v) },
      { key: 'hasSavedCredentials', title: 'Учётные данные сохранены', fmt: fmtBool, badge: r => (r.hasSavedCredentials ? 'ok' : 'muted') },
      { key: 'id', title: 'UUID', hidden: true },
    ],
    onOpen: row => select({ type: 'cluster', serverKey: node.server.key, clusterId: row.id }),
    contextItems: rows => {
      const r = rows[0];
      return [
        { text: 'Открыть кластер', action: () => select({ type: 'cluster', serverKey: node.server.key, clusterId: r.id }) },
        { text: 'Информационные базы', action: () => select({ type: 'cluster', serverKey: node.server.key, clusterId: r.id, section: 'infobases' }) },
        { text: 'Сеансы (пользователи)', action: () => select({ type: 'cluster', serverKey: node.server.key, clusterId: r.id, section: 'sessions' }) },
        '-',
        { text: 'Удалить кластер…', danger: true, hidden: !state.me.isSuperAdmin, action: () => confirmDeleteCluster(node.server.key, r, null) },
      ];
    }
  });
  grid.setRows(node.clusters || []);

  function renderCards() {
    if (!node.clusters || node.clusters.length === 0) {
      return el('p', { class: 'cluster-list-empty' }, 'На сервере нет зарегистрированных кластеров 1С.');
    }

    const gridEl = el('div', { class: 'cluster-hub-grid' });
    for (const cluster of node.clusters) {
      const clusterId = cluster.id;
      const name = cluster.alias || cluster.name;
      const bases = state.infobases.get(cacheKey(serverKey, clusterId));
      const open = section => select({ type: 'cluster', serverKey, clusterId, section });
      const baseCount = el('span', { class: 'cluster-base-count' }, bases ? String(bases.length) : '');
      const menu = [
        { text: 'Соединения', action: () => open('connections') },
        { text: 'Блокировки', action: () => open('locks') },
        { text: 'Рабочие процессы', action: () => open('processes') },
        { text: 'Свойства кластера…', hidden: !state.me.isSuperAdmin, action: () => open('parameters') },
        '-',
        { text: 'Учётные данные…', action: () => askCredentials('Cluster', { serverKey, clusterId }, 'Смена учётных данных администратора кластера.') },
        cluster.hasSavedCredentials ? {
          text: 'Забыть учётные данные',
          action: async () => {
            await api('DELETE', `/api/servers/${encodeURIComponent(serverKey)}/credentials?scope=Cluster&clusterId=${clusterId}&infobaseId=00000000-0000-0000-0000-000000000000`);
            cluster.hasSavedCredentials = false;
            toast('Сохранённые учётные данные удалены', 'ok');
            renderOverview();
            onRefresh();
          },
        } : null,
        '-',
        { text: 'Удалить кластер…', danger: true, hidden: !state.me.isSuperAdmin, action: () => confirmDeleteCluster(serverKey, cluster, bases?.length) },
      ];

      gridEl.append(el('article', { class: 'cluster-hub-card' },
        el('div', { class: 'cluster-hub-identity' },
          el('h3', {}, el('button', { type: 'button', class: 'cluster-hub-name', onclick: () => open() }, name, icon('chevron-right'))),
          el('div', { class: 'cluster-hub-meta-text' },
            cluster.alias ? el('span', {}, cluster.name) : null,
            el('span', { class: 'mono' }, clusterAddress(cluster))),
          el('span', { class: 'cluster-hub-credentials' },
            cluster.hasSavedCredentials ? 'Учётные данные сохранены' : cluster.defaultCredentialUser ? `По умолчанию: ${cluster.defaultCredentialUser}` : 'Учётные данные не заданы')),
        el('div', { class: 'cluster-hub-actions' },
          el('button', { type: 'button', class: 'btn btn-ghost', title: 'Информационные базы', onclick: () => open('infobases') },
            icon('database'), 'Базы', baseCount),
          el('button', { type: 'button', class: 'btn btn-ghost', onclick: () => open('sessions') }, icon('users'), 'Сеансы'),
          actionsMenu(`Действия с кластером «${name}»`, menu, true))));

      if (!bases) {
        api('GET', `${clusterUrl(serverKey, clusterId)}/infobases`).then(rows => {
          baseCount.textContent = String(rows.length);
        }).catch(() => {});
      }
    }
    return gridEl;
  }

  function updateView() {
    contentArea.replaceChildren(viewMode === 'cards' ? (cards ??= renderCards()) : grid.element);
  }

  const viewSelect = el('select', {
    class: 'layout-select',
    'aria-label': 'Представление кластеров',
    onchange: e => {
      viewMode = e.target.value;
      storage.set('server:clusters:view', viewMode);
      updateView();
    },
  }, el('option', { value: 'cards' }, 'Список'), el('option', { value: 'table' }, 'Таблица'));
  viewSelect.value = viewMode;

  const block = sectionBlock({
    title: 'Кластеры',
    meta: `Всего: ${node.clusters?.length ?? 0}`,
    actions: viewSelect,
    body: contentArea,
    fit: true,
  });
  block.classList.add('server-cluster-list');
  updateView();
  return { element: block };
}

function sectionTitle(section) {
  if (section === 'infobases') return 'Информационные базы';
  return SECTIONS.find(([key]) => key === section)?.[1] || section;
}

async function showCluster(serverNode, clusterId, section) {
  const serverKey = serverNode.server.key;
  const cluster = findCluster(serverKey, clusterId);
  if (!cluster) {
    setBreadcrumbs({ text: serverTitle(serverNode), selection: { type: 'server', serverKey } }, 'Кластер не найден');
    setContent(el('div', { class: 'empty-state' },
      el('span', { class: 'material-symbols-outlined', style: 'font-size: 44px; color: var(--text-muted); margin-bottom: 12px;' }, 'hub'),
      el('h3', { style: 'margin: 0 0 8px 0; font-size: 16px; font-weight: 600;' }, 'Кластер не найден'),
      el('p', { style: 'margin: 0 0 16px 0; color: var(--text-muted); font-size: 13px; line-height: 1.4;' },
        'Кластер не найден на этом сервере или доступ к нему ограничен.'),
      el('button', {
        class: 'btn btn-secondary',
        type: 'button',
        onclick: () => select({ type: 'server', serverKey })
      }, 'Перейти к серверу')
    ));
    return;
  }
  clusterId = cluster.id;
  if (cluster.infobasesOnly) section = 'infobases';
  setBreadcrumbs({ text: serverTitle(serverNode), selection: { type: 'server', serverKey } }, cluster.alias || cluster.name, sectionTitle(section));

  const ctx = { serverKey, clusterId };
  const lookup = createLookup(serverKey, clusterId);
  if (cluster.infobasesOnly) {
    const view = buildSectionView('infobases', { serverKey, clusterId, infobaseId: null, lookup, ctx });
    setContent(sectionBlock({ title: 'Доступные информационные базы', body: view.grid.element }));
    state.refreshCurrent = view.refresh;
    await runRefresh();
    return;
  }
  const cardHolder = el('div');
  const open = key => select({ type: 'cluster', serverKey, clusterId, section: key });
  const tab = ([key, title]) => el('button', { class: `tab${key === section ? ' active' : ''}`, onclick: () => open(key) }, title);
  const extra = SECTIONS.filter(([key]) => !PRIMARY_SECTIONS.has(key));
  const current = extra.find(([key]) => key === section);
  const tabs = el('div', { class: 'tabs' },
    [['infobases', 'Информационные базы'], ...SECTIONS.filter(([key]) => PRIMARY_SECTIONS.has(key))].map(tab),
    current ? tab(current) : null,
    el('button', {
      class: 'tab tab-more',
      title: 'Рабочие серверы, менеджеры, сервисы, требования назначения, профили безопасности, лицензии, администраторы',
      onclick: e => {
        e.stopPropagation();
        const rect = e.currentTarget.getBoundingClientRect();
        showContextMenu(rect.left, rect.bottom + 4, extra.map(([key, title]) => ({ text: title, disabled: key === section, action: () => open(key) })));
      },
    }, 'Ещё ▾'));
  const body = el('div', { class: 'grid-wrap' }, el('div', { class: 'empty-state' }, 'Загрузка…'));
  setContent(cardHolder, sectionBlock({ head: tabs, body }));

  loadClusterCard(serverNode, cluster, cardHolder);

  const view = buildSectionView(section, { serverKey, clusterId, infobaseId: null, lookup, ctx });
  body.replaceWith(view.grid.element);
  state.refreshCurrent = view.refresh;
  await runRefresh();
}

async function loadClusterCard(serverNode, cluster, holder) {
  const serverKey = serverNode.server.key;
  const ctx = { serverKey, clusterId: cluster.id };
  const header = info => objectHeader({
    kind: 'Кластер',
    title: cluster.alias || cluster.name,
    subtitle: cluster.alias ? `${cluster.name} (${cluster.host}:${cluster.port})` : `${cluster.host}:${cluster.port}`,
    badges: [
      cluster.alias ? badge('Алиас', 'accent') : null,
      envOf(serverNode) ? badge(envOf(serverNode), envTone(envOf(serverNode))) : null,
      serverNode.agentVersion ? badge(`Платформа ${serverNode.agentVersion}`, 'muted') : null,
      cluster.hasSavedCredentials ? badge('Учётные данные сохранены', 'ok') : null,
    ].filter(Boolean),
    actions: [
      // Одна точка правки имени: алиас и описание входят в свойства; без ответа RAS доступен только алиас.
      state.me.isSuperAdmin ? el('button', {
        class: 'btn',
        onclick: () => info
          ? editCluster(serverKey, info, () => loadClusterCard(serverNode, cluster, holder))
          : editClusterAlias(cluster, () => loadClusterCard(serverNode, cluster, holder)),
      }, 'Свойства кластера…') : null,
      el('button', {
        class: 'btn',
        onclick: () => askCredentials('Cluster', ctx, 'Смена учётных данных администратора кластера.'),
      }, 'Учётные данные…'),
      cluster.hasSavedCredentials ? el('button', {
        class: 'btn btn-ghost',
        onclick: async () => {
          await api('DELETE', `/api/servers/${encodeURIComponent(serverKey)}/credentials?scope=Cluster&clusterId=${cluster.id}&infobaseId=00000000-0000-0000-0000-000000000000`);
          cluster.hasSavedCredentials = false;
          toast('Сохранённые учётные данные удалены', 'ok');
          renderOverview();
          loadClusterCard(serverNode, cluster, holder);
        },
      }, 'Забыть учётные данные') : null,
    ].filter(Boolean),
  });
  const card = el('div', { class: 'card object-card' }, header(null));
  holder.replaceChildren(card);
  try {
    const info = await api('GET', clusterUrl(serverKey, cluster.id), undefined, ctx);
    const loadBalancing = info.loadBalancingMode === 1 ? 'По памяти' : 'По производительности';

    const cKey = cacheKey(serverKey, cluster.id);
    const bases = state.infobases.get(cKey);
    const isEmpty = bases && bases.length === 0;
    const dbmsChecks = state.dbmsChecks?.get(cKey);
    const ghostBases = dbmsChecks ? Object.entries(dbmsChecks).filter(([_, c]) => !c.exists && c.state === 'NOT_FOUND') : [];

    let alertBox = null;
    if (isEmpty) {
      alertBox = el('div', { class: 'alert-banner alert-banner-warn' },
        el('div', { class: 'alert-banner-content' },
          el('div', { class: 'alert-banner-title' }, icon('warn'), 'Пустой кластер 1С'),
          el('div', {}, 'В данном кластере не зарегистрировано ни одной информационной базы. Если кластер тестовый или больше не используется, его можно безопасно удалить с центрального сервера.')
        ),
        state.me.isSuperAdmin ? el('button', {
          class: 'btn btn-danger',
          onclick: () => confirmDeleteCluster(serverKey, cluster, 0)
        }, 'Удалить пустой кластер') : null
      );
    } else if (ghostBases.length > 0) {
      alertBox = el('div', { class: 'alert-banner alert-banner-danger' },
        el('div', { class: 'alert-banner-content' },
          el('div', { class: 'alert-banner-title' }, icon('warn'), `Обнаружено баз, отсутствующих на СУБД: ${ghostBases.length}`),
          el('div', {}, 'Информационная база числится в кластере 1С, но физически отсутствует на сервере СУБД. Проверьте раздел «Информационные базы» или удалите брошенный кластер.')
        ),
        state.me.isSuperAdmin ? el('button', {
          class: 'btn btn-danger',
          onclick: () => confirmDeleteCluster(serverKey, cluster, bases?.length)
        }, 'Удалить кластер') : null
      );
    }

    card.replaceChildren(header(info), ...[alertBox].filter(Boolean), propGroups([
      {
        title: 'Нагрузка и безопасность',
        items: [
          ['Уровень отказоустойчивости', info.sessionFaultToleranceLevel],
          ['Распределение нагрузки', loadBalancing],
          ['Уровень безопасности', info.securityLevel],
        ],
      },
      {
        title: 'Перезапуск рабочих процессов',
        items: [
          ['Интервал перезапуска, с', info.lifetimeLimit],
          ['Допустимый объём памяти, КБ', fmtNum(info.maxMemorySize)],
          ['Интервал превышения памяти, с', info.maxMemoryTimeLimit],
          ['Остановка выключенных через, с', info.expirationTimeout],
        ],
      },
      {
        title: 'Проблемные процессы',
        items: [
          ['Допустимое отклонение ошибок, %', info.errorsCountThreshold],
          ['Завершать принудительно', yesNo(info.killProblemProcesses)],
          ['Дамп при превышении памяти', yesNo(info.killByMemoryWithDump)],
        ],
      },
    ]));
    applyCardCollapse();
  } catch (e) {
    if (e.code !== 'cancelled') card.append(el('div', { class: 'modal-error' }, e.message));
  }
}

let refreshInFlight = null;

async function runRefresh(background = false) {
  const refresh = state.refreshCurrent;
  if (!refresh) return;
  if (refreshInFlight === refresh) return; // уже идёт: не запускать второй параллельный опрос
  const path = getRoutePath();
  refreshInFlight = refresh;
  state.autoRefreshRunning = background === true;
  $('#refreshIcon')?.classList.add('spin');
  const contentEl = $('#content');
  const contentScrollTop = contentEl ? contentEl.scrollTop : 0;
  const contentScrollLeft = contentEl ? contentEl.scrollLeft : 0;
  try {
    setStatus('Загрузка…');
    await refresh();
    if (getRoutePath() !== path) return;
    if (contentEl) {
      if (contentScrollTop > 0) contentEl.scrollTop = contentScrollTop;
      if (contentScrollLeft > 0) contentEl.scrollLeft = contentScrollLeft;
      if (contentScrollTop > 0 || contentScrollLeft > 0) {
        requestAnimationFrame(() => {
          if (getRoutePath() === path) {
            if (contentEl.scrollTop !== contentScrollTop) contentEl.scrollTop = contentScrollTop;
            if (contentEl.scrollLeft !== contentScrollLeft) contentEl.scrollLeft = contentScrollLeft;
          }
        });
      }
    }
    state.lastRefreshAt = Date.now();
    updateRefreshAge();
    setStatus(`Обновлено ${fmtDate(new Date().toISOString())}`, 'ok');
  } catch (e) {
    if (getRoutePath() !== path) return;
    if (e.code === 'cancelled') {
      setStatus('Нужны учётные данные', 'error');
    } else {
      setStatus('Ошибка', 'error');
      if (background !== true) toast(e.message, 'error');
    }
  } finally {
    if (refreshInFlight === refresh) {
      refreshInFlight = null;
      state.autoRefreshRunning = false;
    }
    $('#refreshIcon')?.classList.remove('spin');
  }
}

/** «обновлено 12 с назад» рядом с кнопкой: видно, насколько свежие данные на экране. */
function updateRefreshAge() {
  const node = $('#refreshAge');
  if (!node) return;
  if (!state.lastRefreshAt) { node.textContent = ''; return; }
  const seconds = Math.max(0, Math.round((Date.now() - state.lastRefreshAt) / 1000));
  node.textContent = seconds < 5 ? 'только что'
    : seconds < 60 ? `${seconds} с назад`
      : seconds < 3600 ? `${Math.floor(seconds / 60)} мин назад`
        : `${Math.floor(seconds / 3600)} ч назад`;
}

/** Таблица и загрузчик для раздела кластера или ИБ (infobaseId задан — только объекты этой базы). */
function buildSectionView(section, { serverKey, clusterId, infobaseId, lookup, ctx }) {
  const base = clusterUrl(serverKey, clusterId);
  const query = infobaseId ? `?infobaseId=${infobaseId}` : '';
  const gridId = infobaseId ? `ib-${section}` : section;
  let grid;
  let refresh;

  switch (section) {
    case 'sessions':
      grid = new DataGrid({
        id: gridId,
        columns: sessionColumns(lookup),
        rowKey: r => r.id,
        title: r => `Сеанс ${r.number} · ${r.userName}`,
        selectable: true,
        contextItems: rows => [
          { text: `Завершить сеанс${rows.length > 1 ? `ы (${rows.length})` : ''}…`, danger: true, hidden: !canOn(ctx, 'Operator'), action: () => terminateSessions(ctx, rows, refreshAfter) },
          { text: `Прервать серверный вызов${rows.length > 1 ? ` (${rows.length})` : ''}…`, hidden: !canOn(ctx, 'Operator'), action: () => interruptSessions(ctx, rows, refreshAfter) },
          { text: `Принудительно на ПК пользователя${rows.length > 1 ? ` (${rows.length})` : ''}…`, title: 'Завершить 1cv8c.exe / 1cv8.exe и очистить кэш 1С на ПК пользователя после подтверждения', danger: true, hidden: !canOn(ctx, 'Admin'), action: () => killClientSessions(ctx, rows, refreshAfter) },
          { text: 'Показать блокировки сеанса', hidden: rows.length !== 1, action: () => showSessionLocks(serverKey, clusterId, rows[0], lookup) },
        ],
        toolbar: [el('button', {
          class: 'btn btn-danger operator-only',
          onclick: () => {
            const rows = grid.selectedRows();
            if (!rows.length) toast('Выберите сеансы в таблице');
            else terminateSessions(ctx, rows, refreshAfter);
          },
        }, 'Завершить выбранные'),
        el('button', {
          class: 'btn admin-only',
          title: 'Принудительно завершить 1cv8c.exe / 1cv8.exe на рабочей станции и очистить пользовательский кэш 1С. Требуется подтверждение; несохранённые данные будут потеряны.',
          onclick: () => {
            const rows = grid.selectedRows();
            if (!rows.length) toast('Выберите сеансы в таблице');
            else killClientSessions(ctx, rows, refreshAfter);
          },
        }, 'Завершить процесс и очистить кэш на ПК…')],
      });
      refresh = async () => {
        const [sessions] = await Promise.all([
          lookup.loadSessions(infobaseId),
          lookup.infobases.size ? null : lookup.loadInfobases(),
          lookup.loadProcesses().catch(() => []),
        ]);
        grid.setRows(sessions);
      };
      break;

    case 'connections':
      grid = new DataGrid({
        id: gridId,
        columns: connectionColumns(lookup),
        rowKey: r => r.id,
        title: r => `Соединение ${r.number} · ${r.host}`,
        selectable: true,
        contextItems: rows => [
          { text: `Разорвать соединени${rows.length > 1 ? `я (${rows.length})` : 'е'}…`, danger: true, hidden: !canOn(ctx, 'Operator'), action: () => disconnectConnections(ctx, rows, refreshAfter) },
        ],
      });
      refresh = async () => {
        const [connections] = await Promise.all([
          api('GET', `${base}/connections${query}`, undefined, ctx),
          lookup.infobases.size ? null : lookup.loadInfobases(),
          lookup.loadProcesses().catch(() => []),
        ]);
        grid.setRows(connections);
      };
      break;

    case 'locks':
      grid = new DataGrid({ id: gridId, columns: lockColumns(lookup), rowKey: r => `${r.connectionId}|${r.objectId}|${r.lockedAt}|${r.description}` });
      refresh = async () => {
        const [locks] = await Promise.all([
          api('GET', `${base}/locks${query}`, undefined, ctx),
          lookup.loadSessions(infobaseId),
          lookup.infobases.size ? null : lookup.loadInfobases(),
        ]);
        grid.setRows(locks);
      };
      break;

    case 'problems': {
      let problemFilter = storage.get('cluster:problemFilter', 'all');
      let cachedProblems = [];
      const filterProblems = list => {
        if (!Array.isArray(list)) return [];
        if (problemFilter === 'critical') return list.filter(r => r.severity === 'critical');
        if (problemFilter === 'jobs') return list.filter(r => r.appId === 'BackgroundJob');
        if (problemFilter === 'users') return list.filter(r => r.appId !== 'BackgroundJob');
        return list;
      };

      const filterSelect = el('select', {
        class: 'filter-select',
        title: 'Фильтрация проблемных сеансов',
        onchange: e => {
          problemFilter = e.target.value;
          storage.set('cluster:problemFilter', problemFilter);
          grid.setRows(filterProblems(cachedProblems));
        }
      },
        el('option', { value: 'all', selected: problemFilter === 'all' }, 'Все проблемы'),
        el('option', { value: 'critical', selected: problemFilter === 'critical' }, 'Только критические'),
        el('option', { value: 'jobs', selected: problemFilter === 'jobs' }, 'Только фоновые задания'),
        el('option', { value: 'users', selected: problemFilter === 'users' }, 'Только сеансы пользователей')
      );

      grid = new DataGrid({
        id: gridId,
        columns: problemColumns(lookup),
        rowKey: r => r.id,
        title: r => `Проблемный сеанс ${r.number} · ${r.userName || r.appId}`,
        selectable: true,
        emptyIcon: 'ok',
        emptyTitle: 'Потенциальных проблем не обнаружено',
        emptySubtitle: 'Все активные сеансы и фоновые задания укладываются в штатные лимиты производительности',
        contextItems: rows => [
          { text: `Завершить сеанс${rows.length > 1 ? `ы (${rows.length})` : ''}…`, danger: true, hidden: !canOn(ctx, 'Operator'), action: () => terminateSessions(ctx, rows, refreshAfter) },
          { text: `Прервать серверный вызов${rows.length > 1 ? ` (${rows.length})` : ''}…`, hidden: !canOn(ctx, 'Operator'), action: () => interruptSessions(ctx, rows, refreshAfter) },
          { text: `Принудительно на ПК пользователя${rows.length > 1 ? ` (${rows.length})` : ''}…`, title: 'Завершить 1cv8c.exe / 1cv8.exe и очистить кэш 1С на ПК пользователя после подтверждения', danger: true, hidden: !canOn(ctx, 'Admin'), action: () => killClientSessions(ctx, rows, refreshAfter) },
          { text: 'Показать блокировки сеанса', hidden: rows.length !== 1, action: () => showSessionLocks(serverKey, clusterId, rows[0], lookup) },
          { text: 'Перейти к информационной базе', hidden: rows.length !== 1 || !rows[0].infobaseId, action: () => select({ type: 'infobase', serverKey, clusterId, infobaseId: rows[0].infobaseId }) },
        ],
        toolbar: [
          filterSelect,
          el('button', {
            class: 'btn btn-danger operator-only',
            title: 'Завершить выбранные проблемные сеансы',
            onclick: () => {
              const rows = grid.selectedRows();
              if (!rows.length) toast('Выберите сеансы в таблице');
              else terminateSessions(ctx, rows, refreshAfter);
            },
          }, 'Завершить выбранные'),
          el('button', {
            class: 'btn operator-only',
            title: 'Прервать текущие вызовы СУБД/сервера без завершения сеансов',
            onclick: () => {
              const rows = grid.selectedRows();
              if (!rows.length) toast('Выберите сеансы в таблице');
              else interruptSessions(ctx, rows, refreshAfter);
            },
          }, 'Прервать вызовы'),
          el('button', {
            class: 'btn admin-only',
            title: 'Принудительно завершить 1cv8c.exe / 1cv8.exe и очистить кэш на ПК пользователя. Несохранённые данные будут потеряны; требуется подтверждение.',
            onclick: () => {
              const rows = grid.selectedRows();
              if (!rows.length) toast('Выберите сеансы в таблице');
              else killClientSessions(ctx, rows, refreshAfter);
            },
          }, 'Завершить процесс и очистить кэш на ПК…'),
        ],
      });

      refresh = async () => {
        const [sessions] = await Promise.all([
          lookup.loadSessions(infobaseId),
          lookup.infobases.size ? null : lookup.loadInfobases(),
          lookup.loadProcesses().catch(() => []),
        ]);
        cachedProblems = analyzeSessionProblems(sessions, lookup);
        grid.setRows(filterProblems(cachedProblems));
      };
      break;
    }

    case 'infobases': {
      let clusterLockFilter = storage.get('cluster-infobases:lockFilter', 'all');
      let cachedInfobases = [];
      const filterClusterRows = list => {
        if (!Array.isArray(list)) return [];
        if (clusterLockFilter === 'blockedSessions') return list.filter(r => r.sessionsDeny === true);
        if (clusterLockFilter === 'blockedJobs') return list.filter(r => r.scheduledJobsDeny === true);
        if (clusterLockFilter === 'anyLock') return list.filter(r => r.sessionsDeny === true || r.scheduledJobsDeny === true);
        return list;
      };
      const lockBox = lockSelect('cluster-infobases:lockFilter', () => {
        clusterLockFilter = storage.get('cluster-infobases:lockFilter', 'all');
        grid.setRows(filterClusterRows(cachedInfobases));
      });
      const checkDbmsBtn = el('button', {
        class: 'btn',
        title: 'Проверить физическое наличие баз на сервере СУБД (MSSQL/PostgreSQL)',
        onclick: async () => {
          setStatus('Проверка наличия баз на сервере СУБД…');
          try {
            const checks = await api('GET', `/api/servers/${encodeURIComponent(serverKey)}/clusters/${clusterId}/check-dbms`);
            if (!state.dbmsChecks) state.dbmsChecks = new Map();
            state.dbmsChecks.set(cacheKey(serverKey, clusterId), checks);
            grid.setRows(filterClusterRows(cachedInfobases));
            const missing = Object.values(checks).filter(c => !c.exists && c.state === 'NOT_FOUND');
            if (missing.length > 0) {
              toast(`Обнаружено ${missing.length} баз-призраков (отсутствуют на СУБД)!`, 'warn');
            } else {
              toast('Все проверенные базы присутствуют на сервере СУБД', 'ok');
            }
          } catch (err) {
            toast(err.message || 'Ошибка проверки СУБД', 'error');
          } finally {
            setStatus('');
          }
        }
      }, icon('radar'), 'Проверить на СУБД');

      grid = new DataGrid({
        id: gridId,
        columns: infobaseColumns,
        filters: [lockBox],
        rowKey: r => r.id,
        selectable: true,
        onOpen: row => select({ type: 'infobase', serverKey, clusterId, infobaseId: row.id, infobaseName: row.name }),
        contextItems: rows => infobaseMenu(ctx, rows, refreshAfter),
        toolbar: [
          el('button', { class: 'btn admin-only', onclick: () => infobaseForm(ctx, null, refreshAfter) }, 'Создать базу…'),
          checkDbmsBtn,
        ],
      });
      refresh = async () => {
        cachedInfobases = await lookup.loadInfobases();
        grid.setRows(filterClusterRows(cachedInfobases));
        renderOverview();
      };
      break;
    }

    case 'processes':
      grid = new DataGrid({ id: gridId, columns: processColumns, rowKey: r => r.id, title: r => `Рабочий процесс ${r.host}:${r.port} · PID ${r.pid}` });
      refresh = async () => grid.setRows(await lookup.loadProcesses());
      break;

    case 'working-servers':
      grid = new DataGrid({
        id: gridId,
        columns: workingServerColumns,
        rowKey: r => r.id,
        onOpen: row => (canOn(ctx, 'Admin') ? workingServerForm(ctx, row, refreshAfter) : null),
        contextItems: rows => [
          { text: 'Изменить…', hidden: !canOn(ctx, 'Admin'), action: () => workingServerForm(ctx, rows[0], refreshAfter) },
          { text: 'Удалить рабочий сервер…', danger: true, hidden: !canOn(ctx, 'Admin'), action: () => deleteWorkingServer(ctx, rows[0], refreshAfter) },
        ],
        toolbar: [el('button', { class: 'btn admin-only', onclick: () => workingServerForm(ctx, null, refreshAfter) }, 'Добавить…')],
      });
      refresh = async () => grid.setRows(await api('GET', `${base}/working-servers`, undefined, ctx));
      break;

    case 'managers':
      grid = new DataGrid({ id: gridId, columns: managerColumns, rowKey: r => r.id });
      refresh = async () => grid.setRows(await lookup.loadManagers());
      break;

    case 'services':
      grid = new DataGrid({ id: gridId, columns: serviceColumns(lookup), rowKey: r => r.name });
      refresh = async () => {
        const [services] = await Promise.all([api('GET', `${base}/services`, undefined, ctx), lookup.loadManagers()]);
        grid.setRows(services);
      };
      break;

    case 'assignment-rules':
      grid = new DataGrid({
        id: gridId,
        columns: assignmentRuleColumns,
        rowKey: r => `${r.workingServerId}|${r.rule.id}`,
        title: r => `Требование · ${r.workingServerName}`,
        onOpen: row => (canOn(ctx, 'Admin') ? assignmentRuleForm(ctx, row, grid.rows, refreshAfter) : null),
        contextItems: rows => [
          { text: 'Изменить…', hidden: !canOn(ctx, 'Admin'), action: () => assignmentRuleForm(ctx, rows[0], grid.rows, refreshAfter) },
          { text: 'Удалить требование…', danger: true, hidden: !canOn(ctx, 'Admin'), action: () => deleteAssignmentRule(ctx, rows[0], refreshAfter) },
        ],
        toolbar: [
          el('button', { class: 'btn admin-only', onclick: () => assignmentRuleForm(ctx, null, grid.rows, refreshAfter) }, 'Добавить…'),
          el('button', { class: 'btn admin-only', onclick: () => applyAssignmentRules(ctx, 'Partial') }, 'Применить частично'),
          el('button', { class: 'btn admin-only', onclick: () => applyAssignmentRules(ctx, 'Full') }, 'Применить полностью'),
        ],
      });
      refresh = async () => grid.setRows(await api('GET', `${base}/assignment-rules`, undefined, ctx));
      break;

    case 'security-profiles':
      grid = new DataGrid({
        id: gridId,
        columns: securityProfileColumns,
        rowKey: r => r.name,
        title: r => `Профиль безопасности ${r.name}`,
        onOpen: row => (canOn(ctx, 'Admin') ? securityProfileForm(ctx, row, refreshAfter) : null),
        contextItems: rows => [
          { text: 'Изменить…', hidden: !canOn(ctx, 'Admin'), action: () => securityProfileForm(ctx, rows[0], refreshAfter) },
          { text: 'Удалить профиль…', danger: true, hidden: !canOn(ctx, 'Admin'), action: () => dropSecurityProfile(ctx, rows[0], refreshAfter) },
        ],
        toolbar: [el('button', { class: 'btn admin-only', onclick: () => securityProfileForm(ctx, null, refreshAfter) }, 'Создать…')],
      });
      refresh = async () => grid.setRows(await api('GET', `${base}/security-profiles`, undefined, ctx));
      break;

    case 'licenses':
      grid = new DataGrid({ id: gridId, columns: licenseColumns, rowKey: r => `${r.kind}|${r.presentation}` });
      refresh = async () => grid.setRows(await api('GET', `${base}/licenses`, undefined, ctx));
      break;

    case 'admins':
      grid = new DataGrid({ id: gridId, columns: adminColumns, rowKey: r => r.name });
      refresh = async () => grid.setRows(await api('GET', `${base}/admins`, undefined, ctx));
      break;

    default:
      grid = new DataGrid({ id: 'unknown', columns: [{ key: 'x', title: '' }], rowKey: () => '' });
      refresh = async () => grid.setRows([]);
  }

  function refreshAfter() {
    return runRefresh();
  }

  return { grid, refresh };
}

// ---------- Информационная база ----------

async function showInfobase(serverNode, clusterId, infobaseId, tab = null) {
  const serverKey = serverNode.server.key;
  const cluster = findCluster(serverKey, clusterId);
  if (!cluster) {
    setContent(el('div', { class: 'empty-state' }, 'Кластер не найден. Обновите дерево.'));
    return;
  }
  clusterId = cluster.id;
  const ctx = { serverKey, clusterId, infobaseId };
  const lookup = createLookup(serverKey, clusterId);
  const summary = lookup.infobases.get(infobaseId)
    || state.infobases.get(cacheKey(serverKey, clusterId))?.find(ib => ib.id === infobaseId);
  const activeTab = tab || storage.get('infobase:tab', 'sessions');
  if (summary?.name && state.selected?.type === 'infobase' && state.selected.infobaseId === infobaseId) {
    state.selected.infobaseName = summary.name;
    syncHash(true);
  }
  setBreadcrumbs({ text: serverTitle(serverNode), selection: { type: 'server', serverKey } },
    { text: cluster.alias || cluster.name, selection: { type: 'cluster', serverKey, clusterId } }, summary?.name || infobaseId);

  const card = el('div', { class: 'card object-card' },
    objectHeader({ kind: 'Информационная база', title: summary?.name || 'Информационная база', subtitle: summary?.description || '' }));
  const tabs = el('div', { class: 'tabs' }, [['sessions', 'Сеансы'], ['connections', 'Соединения'], ['locks', 'Блокировки'], ['problems', 'Потенциальные проблемы']].map(([key, title]) =>
    el('button', {
      class: `tab${key === activeTab ? ' active' : ''}`,
      onclick: () => {
        storage.set('infobase:tab', key);
        showInfobase(serverNode, clusterId, infobaseId, key);
      },
    }, title)));
  const view = buildSectionView(activeTab, { serverKey, clusterId, infobaseId, lookup, ctx });
  setContent(card, sectionBlock({ head: tabs, body: view.grid.element }));

  const reloadCard = () => loadInfobaseCard(card, ctx, () => showInfobase(serverNode, clusterId, infobaseId, activeTab));
  state.refreshCurrent = view.refresh;
  await reloadCard();
  await runRefresh();
}

async function loadInfobaseCard(card, ctx, reload) {
  const url = `${clusterUrl(ctx.serverKey, ctx.clusterId)}/infobases/${ctx.infobaseId}`;
  try {
    const info = await api('GET', url, undefined, ctx);
    updateNavInfobaseAccess(ctx, info);
    // Список баз мог ещё не загрузиться — тогда в строке пути стоит UUID, заменяем его именем.
    const lastCrumb = $('#breadcrumbs').querySelector('b'); // последний элемент строки — кнопка «Ссылка», имя объекта в <b>
    if (info.name && lastCrumb?.textContent === ctx.infobaseId) lastCrumb.textContent = info.name;
    if (info.name && state.selected?.type === 'infobase' && state.selected.infobaseId === ctx.infobaseId) {
      if (state.selected.infobaseName !== info.name) {
        state.selected.infobaseName = info.name;
        syncHash(true);
      }
    }
    const blocked = !!info.sessionsDeny;
    if (canOpenView('repositories') && !state.repositories && !state.repositoriesLoading) loadRepositories();
    const matchedRepo = findRepositoryForInfobase(info.name);
    const repoBadge = matchedRepo ? el('button', {
      class: 'ib-repo-badge',
      title: `Хранилище: ${matchedRepo.name} (${preferredRepoAddress(matchedRepo)}). Нажмите для свойств.`,
      onclick: () => showRepositoryDetail(matchedRepo)
    }, icon('source'), `Хранилище: ${matchedRepo.name}`) : null;

    card.replaceChildren(
      objectHeader({
        kind: 'Информационная база',
        title: info.name,
        subtitle: info.description,
        badges: [
          badge(blocked ? 'Сеансы заблокированы' : 'Сеансы разрешены', blocked ? 'error' : 'ok'),
          badge(info.scheduledJobsDeny ? 'Регламентные запрещены' : 'Регламентные разрешены', info.scheduledJobsDeny ? 'warn' : 'ok'),
          info.licenseDistribution === 1 ? badge('Лицензии выдаёт сервер', 'muted') : null,
          repoBadge,
        ].filter(Boolean),
        actions: [
          el('button', { class: 'btn btn-accent operator-only', onclick: () => accessDialog(ctx, info, reload) }, 'Блокировки…'),
          el('button', { class: 'btn admin-only', onclick: () => infobaseForm(ctx, info, reload) }, 'Свойства…'),
          ...(canOn(ctx, 'Admin') ? [el('button', { class: 'btn btn-danger', onclick: () => dropInfobase(ctx, info) }, 'Удалить базу…')] : []),
          el('a', { class: 'btn', href: `${url}/v8i`, download: '' }, 'Ярлык .v8i'),
          moreActionsButton([
            {
              text: 'Учётные данные администратора ИБ…',
              action: () => askCredentials('Infobase', ctx, 'Смена учётных данных администратора информационной базы.').then(ok => ok && reload()),
            },
            state.me.isSuperAdmin ? '-' : null,
            {
              text: 'Удалить информационную базу…',
              danger: true,
              hidden: !canOn(ctx, "Admin"),
              action: () => dropInfobase(ctx, info),
            },
          ].filter(Boolean)),
        ],
      }),
      propGroups([
        {
          title: 'База данных',
          items: [
            ['СУБД', info.dbms],
            [
              'Сервер БД',
              el('span', { title: info.dbServer && info.dbServer !== (info.dbServerHost || '') ? `Подключение кластера: ${info.dbServer}` : '' }, info.dbServerHost || info.dbServer)
            ],
            ['База данных', info.dbName],
            ['Пользователь БД', info.dbUser],
            ['Смещение дат', info.dateOffset],
          ],
        },
        {
          title: 'Параметры',
          items: [
            ['Язык', info.locale],
            ['Выдача лицензий сервером', yesNo(info.licenseDistribution === 1)],
            ['Уровень безопасности', info.securityLevel],
            ['Профиль безопасности', info.securityProfileName],
          ],
        },
        {
          title: blocked ? 'Блокировка сеансов · включена' : 'Блокировка сеансов',
          items: [
            ['Начало', fmtDate(info.deniedFrom)],
            ['Конец', fmtDate(info.deniedTo)],
            ['Сообщение', info.deniedMessage],
            ['Код разрешения', info.permissionCode],
            ['Параметр', info.deniedParameter],
          ],
        },
      ]));
    card.classList.toggle('object-blocked', blocked);
    applyCardCollapse();
  } catch (e) {
    if (e.code !== 'cancelled') {
      card.append(el('div', { class: 'modal-error' }, e.message));
    } else {
      card.append(el('div', { class: 'modal-note' }, 'Свойства базы доступны после ввода учётных данных администратора ИБ.'),
        el('div', { class: 'card-actions' }, el('button', { class: 'btn', onclick: reload }, 'Ввести учётные данные')));
    }
  }
}

// ---------- Действия ----------

async function terminateSessions(ctx, rows, after) {
  const message = el('input', { type: 'text', class: 'full-width' });
  const list = el('ul', { class: 'session-termination-list', tabindex: 0, 'aria-label': 'Выбранные сеансы' },
    rows.map(row => el('li', {}, [row.number, row.userName, fmtApp(row.appId)].filter(Boolean).join(' · '))));
  const extra = el('div', { class: 'session-termination-fields' }, list,
    el('label', {}, 'Сообщение пользователю (необязательно)', message));
  const ok = await confirmDialog('Завершение сеансов', 'Выбрано сеансов: ' + rows.length,
    { okText: 'Завершить', danger: true, extra, cls: 'session-termination', rememberSize: false });
  if (!ok) return;
  try {
    const result = await api('POST', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/sessions/terminate`, {
      infobaseId: ctx.infobaseId,
      sessionIds: rows.map(r => r.id),
      message: message.value,
    }, ctx);
    toast(`Завершено сеансов: ${result.terminated} из ${result.requested}`, 'ok');
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
  await after();
}

const CLIENT_KILL_STATUS = {
  Ready: ['Будет завершён', 'ok'],
  Skipped: ['Пропущен', 'muted'],
  NotFound: ['Процесс не найден', 'warn'],
  Ambiguous: ['Неоднозначно', 'warn'],
  Error: ['Ошибка', 'error'],
};

/**
 * Завершение клиентов 1С на компьютерах пользователей: сначала предпросмотр (какой процесс у какого сеанса),
 * затем завершение только однозначно найденных. Служебные сеансы (сервер администрирования, фоновые,
 * конфигуратор, веб-клиент) сервер пропускает сам.
 */
async function killClientSessions(ctx, rows, after) {
  const url = clusterUrl(ctx.serverKey, ctx.clusterId);
  let plan;
  try {
    plan = await api('POST', `${url}/sessions/client-plan`, { sessionIds: rows.map(r => r.id) }, ctx);
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
    return;
  }

  const ready = plan.filter(p => p.status === 'Ready');
  const cell = (...content) => el('td', {}, ...content);
  const table = el('table', { class: 'grid' },
    el('thead', {}, el('tr', {}, ...['Сеанс', 'Пользователь', 'Компьютер', 'Приложение', 'База', 'Начало сеанса', 'Процесс', 'Владелец', 'Состояние']
      .map(t => el('th', {}, t)))),
    el('tbody', {}, ...plan.map(p => {
      const [text, tone] = CLIENT_KILL_STATUS[p.status] || [p.status, 'muted'];
      return el('tr', { title: p.reason || '' },
        cell(String(p.sessionNumber || '')),
        cell(p.userName),
        cell(p.host),
        cell(fmtApp(p.appId)),
        cell(p.infobaseName),
        cell(fmtDate(p.sessionStartedAt)),
        cell(p.processId ? `${p.processName} · PID ${p.processId} · ${fmtDate(p.processStartedAt)}` : ''),
        cell(p.processOwner),
        cell(badge(text, tone), p.reason ? el('div', { class: 'modal-note' }, p.reason) : null));
    })));

  const clearCache = el('input', { type: 'checkbox', checked: true });
  const message = el('input', { type: 'text', placeholder: 'Сообщение пользователю (необязательно)', class: 'full-width' });
  const note = ready.length
    ? `Принудительно завершить процессы 1cv8c.exe / 1cv8.exe на рабочих станциях пользователей: ${ready.length} из ${plan.length}? Несохранённые данные будут потеряны без возможности восстановления. Соответствующие сеансы кластера также будут закрыты.`
    : 'Нет сеансов, процесс которых найден однозначно: завершать нечего.';

  const ok = await new Promise(resolve => {
    openModal({
      title: 'Подтверждение: завершение процессов и очистка кэша на ПК',
      wide: true,
      body: [
        el('div', { class: 'modal-note' }, note),
        el('div', { style: 'overflow: auto; max-height: 50vh; margin: 10px 0;' }, table),
        ready.length ? el('div', { class: 'form-grid' },
          el('label', { class: 'check', style: 'grid-column: 1 / -1;' }, clearCache, 'Очистить кэш 1С: папки баз (GUID) и snccntx* в AppData\\Local\\1C\\1cv8 и AppData\\Roaming\\1C\\1cv8. Настройки сохраняются. Если открыт другой клиент пользователя, кэш не очищается.'),
          el('label', {}, 'Сообщение'), message) : null,
      ],
      buttons: ready.length
        ? [
          { text: 'Отмена', onClick: () => { resolve(false); return true; } },
          { text: `Подтвердить завершение (${ready.length})`, cls: 'btn-danger', onClick: () => { resolve(true); return true; } },
        ]
        : [{ text: 'Закрыть', default: true, onClick: () => { resolve(false); return true; } }],
      onDismiss: () => resolve(false),
    });
  });
  if (!ok) return;

  try {
    const results = await api('POST', `${url}/sessions/client-kill`, {
      targets: ready.map(p => ({ sessionId: p.sessionId, processId: p.processId })),
      clearCache: clearCache.checked,
      message: message.value,
    }, ctx);
    const killed = results.filter(r => r.processKilled).length;
    const failed = results.filter(r => !r.processKilled);
    toast(`Завершено клиентов: ${killed} из ${results.length}`, failed.length ? 'warn' : 'ok');
    if (results.length) {
      openModal({
        title: 'Результат завершения процессов и очистки кэша',
        wide: true,
        body: el('div', {}, ...results.map(r => el('div', { class: 'modal-note' },
          `${r.sessionNumber} ${r.userName} (${r.host}${r.processId ? `, PID ${r.processId}` : ''}): ${r.message}`))),
        buttons: [{ text: 'Закрыть', default: true }],
      });
    }
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
  await after();
}

async function interruptSessions(ctx, rows, after) {
  const message = el('input', { type: 'text', placeholder: 'Сообщение пользователю (необязательно)', class: 'full-width' });
  const names = rows.slice(0, 10).map(r => `${r.number} ${r.userName}`).join(', ') + (rows.length > 10 ? ` и ещё ${rows.length - 10}` : '');
  const ok = await confirmDialog('Прерывание серверного вызова',
    `Прервать текущий серверный вызов в ${rows.length} сеансе(ах): ${names}? Сеансы останутся, прервётся только выполняемая операция.`,
    { okText: 'Прервать', danger: true, extra: message });
  if (!ok) return;
  try {
    const result = await api('POST', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/sessions/interrupt`, {
      infobaseId: ctx.infobaseId,
      sessionIds: rows.map(r => r.id),
      message: message.value,
    }, ctx);
    toast(`Прервано вызовов: ${result.interrupted} из ${result.requested}`, 'ok');
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
  await after();
}

async function disconnectConnections(ctx, rows, after) {
  const ok = await confirmDialog('Разрыв соединений', `Разорвать ${rows.length} соединение(й)?`, { okText: 'Разорвать', danger: true });
  if (!ok) return;
  let done = 0;
  for (const row of rows) {
    try {
      await api('POST', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/connections/disconnect`,
        { processId: row.processId, connectionId: row.id, infobaseId: ctx.infobaseId }, { ...ctx, infobaseId: row.infobaseId });
      done++;
    } catch (e) {
      if (e.code === 'cancelled') break;
      toast(`Соединение ${row.number}: ${e.message}`, 'error');
    }
  }
  if (done) toast(`Разорвано соединений: ${done}`, 'ok');
  await after();
}

async function showSessionLocks(serverKey, clusterId, session, lookup) {
  const ctx = { serverKey, clusterId };
  try {
    const locks = await api('GET', `${clusterUrl(serverKey, clusterId)}/locks?infobaseId=${session.infobaseId}`, undefined, ctx);
    lookup.sessions.set(session.id, session);
    const grid = new DataGrid({ id: 'session-locks', columns: lockColumns(lookup), rowKey: r => `${r.connectionId}|${r.objectId}|${r.lockedAt}` });
    grid.setRows(locks.filter(l => l.sessionId === session.id));
    openModal({ title: `Блокировки сеанса ${session.number} (${session.userName})`, body: grid.element, wide: true, buttons: [{ text: 'Закрыть' }] });
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
}

function infobaseMenu(ctx, rows, after) {
  const single = rows.length === 1 ? rows[0] : null;
  // ctx = null: строки из разных кластеров (общая таблица баз), адрес берётся из строки.
  const ibCtx = row => ctx
    ? { ...ctx, infobaseId: row.id }
    : { serverKey: row.serverKey, clusterId: row.clusterId, infobaseId: row.id };
  const bulk = async (update, text) => {
    let done = 0;
    for (const row of rows) {
      try {
        await patchAccess(ibCtx(row), update, false);
        done++;
      } catch (e) {
        if (e.code === 'cancelled') break;
        toast(`${row.name}: ${e.message}`, 'error');
      }
    }
    toast(`${text}: ${done} из ${rows.length}`, done ? 'ok' : 'error');
  };
  return [
    { text: 'Открыть', hidden: !single, action: () => select({ type: 'infobase', ...ibCtx(single), infobaseName: single.name }) },
    { text: 'Скачать ярлык .v8i', hidden: !single, action: () => { const c = ibCtx(single); window.location.href = `${clusterUrl(c.serverKey, c.clusterId)}/infobases/${single.id}/v8i`; } },
    { text: `Список баз .v8i для выбранных (${rows.length})`, hidden: rows.length < 2, action: () => exportV8i(rows.map(row => ({ row, c: ibCtx(row) }))) },
    '-',
    { text: 'Заблокировать начало сеансов', hidden: !rows.every(r => canOn(ibCtx(r), 'Operator')), action: () => bulk({ sessionsDeny: true }, 'Блокировка сеансов включена') },
    { text: 'Снять блокировку сеансов', hidden: !rows.every(r => canOn(ibCtx(r), 'Operator')), action: () => bulk({ sessionsDeny: false }, 'Блокировка сеансов снята') },
    { text: 'Запретить регламентные задания', hidden: !rows.every(r => canOn(ibCtx(r), 'Operator')), action: () => bulk({ scheduledJobsDeny: true }, 'Регламентные запрещены') },
    { text: 'Разрешить регламентные задания', hidden: !rows.every(r => canOn(ibCtx(r), 'Operator')), action: () => bulk({ scheduledJobsDeny: false }, 'Регламентные разрешены') },
    '-',
    { text: 'Удалить базу…', danger: true, hidden: !single || !canOn(ibCtx(single), "Admin"), action: () => dropInfobase(ibCtx(single), single).then(after) },
  ];
}

/** Один файл .v8i на несколько баз: адрес кластера берётся из дерева серверов. */
function exportV8i(items) {
  const list = items.map(({ row, c }) => {
    const cluster = findServer(c.serverKey)?.clusters.find(x => x.id === c.clusterId);
    return cluster ? { name: row.name, host: cluster.host, port: cluster.port, id: row.id } : null;
  }).filter(Boolean);
  if (!list.length) return;
  downloadBlob(new Blob(['\ufeff' + v8iList(list)], { type: 'application/octet-stream' }), `infobases-${fileStamp()}.v8i`);
  toast(`В список .v8i добавлено баз: ${list.length}`, 'ok');
}

async function patchAccess(ctx, update, notify = true) {
  try {
    const result = await api('PATCH', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/infobases/${ctx.infobaseId}/access`, update, ctx);
    updateNavInfobaseAccess(ctx, result);
    if (notify) toast('Сохранено', 'ok');
    return result;
  } catch (e) {
    if (notify && e.code !== 'cancelled') toast(e.message, 'error');
    throw e;
  }
}

function accessDialog(ctx, info, after) {
  const sessionsDeny = el('input', { type: 'checkbox', checked: info.sessionsDeny });
  const from = el('input', { type: 'datetime-local', value: toLocalInput(info.deniedFrom) });
  const to = el('input', { type: 'datetime-local', value: toLocalInput(info.deniedTo) });
  const message = el('textarea', { rows: '3' });
  message.value = info.deniedMessage || '';
  const code = el('input', { type: 'text', value: info.permissionCode || '' });
  const parameter = el('input', { type: 'text', value: info.deniedParameter || '' });
  const jobs = el('input', { type: 'checkbox', checked: info.scheduledJobsDeny });
  const error = el('div', { class: 'modal-error' });

  openModal({
    title: `Блокировки: ${info.name}`,
    body: [error, el('div', { class: 'form-grid' },
      el('label', { class: 'check' }, sessionsDeny, 'Блокировка начала сеансов включена'),
      el('label', {}, 'Начало'), from,
      el('label', {}, 'Конец'), to,
      el('label', {}, 'Сообщение'), message,
      el('label', {}, 'Код разрешения'), code,
      el('label', {}, 'Параметр блокировки'), parameter,
      el('label', { class: 'check' }, jobs, 'Блокировка регламентных заданий включена'))],
    buttons: [
      { text: 'Отмена' },
      {
        text: 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          try {
            await patchAccess(ctx, {
              sessionsDeny: sessionsDeny.checked,
              deniedFrom: fromLocalInput(from.value),
              deniedTo: fromLocalInput(to.value),
              deniedMessage: message.value,
              permissionCode: code.value,
              deniedParameter: parameter.value,
              scheduledJobsDeny: jobs.checked,
            }, false);
            toast('Блокировки сохранены', 'ok');
            after();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
}

function formField(label, input) {
  return [el('label', {}, label), input];
}

function numberInput(value) {
  return el('input', { type: 'number', value: String(value ?? 0) });
}

function infobaseForm(ctx, info, after) {
  const creating = !info;
  const current = info || {
    name: '', description: '', dbms: 'MSSQLServer', dbServer: '', dbName: '', dbUser: '', dbPassword: '',
    locale: 'ru_RU', dateOffset: 2000, securityLevel: 0, licenseDistribution: 1, scheduledJobsDeny: false,
    sessionsDeny: false, deniedFrom: '0001-01-01T00:00:00', deniedTo: '0001-01-01T00:00:00', deniedMessage: '', deniedParameter: '',
    permissionCode: '', externalSessionManagerConnectionString: '', externalSessionManagerRequired: false,
    securityProfileName: '', safeModeSecurityProfileName: '', reserveWorkingProcesses: false,
  };
  const f = {
    name: el('input', { type: 'text', value: current.name }),
    description: el('input', { type: 'text', value: current.description }),
    dbms: el('select', {}, DBMS_TYPES.map(t => el('option', { value: t, selected: t === current.dbms }, t))),
    dbServer: el('input', { type: 'text', value: current.dbServer }),
    dbName: el('input', { type: 'text', value: current.dbName }),
    dbUser: el('input', { type: 'text', value: current.dbUser }),
    dbPassword: el('input', { type: 'password', placeholder: creating ? '' : 'не менять', autocomplete: 'new-password' }),
    locale: el('input', { type: 'text', value: current.locale }),
    dateOffset: numberInput(current.dateOffset),
    securityLevel: numberInput(current.securityLevel),
    licenseDistribution: el('select', {},
      el('option', { value: '1', selected: current.licenseDistribution === 1 }, 'Разрешена'),
      el('option', { value: '0', selected: current.licenseDistribution !== 1 }, 'Запрещена')),
    securityProfileName: el('input', { type: 'text', value: current.securityProfileName }),
    safeModeSecurityProfileName: el('input', { type: 'text', value: current.safeModeSecurityProfileName }),
    externalSessionManagerConnectionString: el('input', { type: 'text', value: current.externalSessionManagerConnectionString }),
    externalSessionManagerRequired: el('input', { type: 'checkbox', checked: current.externalSessionManagerRequired }),
    reserveWorkingProcesses: el('input', { type: 'checkbox', checked: current.reserveWorkingProcesses }),
    scheduledJobsDeny: el('input', { type: 'checkbox', checked: current.scheduledJobsDeny }),
    createDatabase: el('input', { type: 'checkbox', checked: false }),
  };
  const error = el('div', { class: 'modal-error' });

  openModal({
    title: creating ? 'Новая информационная база' : `Свойства: ${current.name}`,
    wide: true,
    body: [error, el('div', { class: 'form-grid' },
      ...formField('Имя', f.name),
      ...formField('Описание', f.description),
      el('div', { class: 'section' }, 'База данных'),
      ...formField('Тип СУБД', f.dbms),
      ...formField('Сервер баз данных', f.dbServer),
      ...formField('Имя базы данных', f.dbName),
      ...formField('Пользователь БД', f.dbUser),
      ...formField('Пароль БД', f.dbPassword),
      creating ? el('label', { class: 'check' }, f.createDatabase, 'Создать базу данных в СУБД, если она отсутствует') : null,
      el('div', { class: 'section' }, 'Параметры'),
      ...formField('Язык (код)', f.locale),
      ...formField('Смещение дат', f.dateOffset),
      ...formField('Уровень безопасности', f.securityLevel),
      ...formField('Выдача лицензий сервером', f.licenseDistribution),
      ...formField('Профиль безопасности', f.securityProfileName),
      ...formField('Профиль безопасного режима', f.safeModeSecurityProfileName),
      ...formField('Внешнее управление сеансами', f.externalSessionManagerConnectionString),
      el('label', { class: 'check' }, f.externalSessionManagerRequired, 'Обязательное использование внешнего управления сеансами'),
      el('label', { class: 'check' }, f.reserveWorkingProcesses, 'Резервировать рабочие процессы'),
      el('label', { class: 'check' }, f.scheduledJobsDeny, 'Блокировка регламентных заданий включена'))],
    buttons: [
      { text: 'Отмена' },
      {
        text: creating ? 'Создать' : 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          const infobase = {
            ...current,
            name: f.name.value.trim(),
            description: f.description.value,
            dbms: f.dbms.value,
            dbServer: f.dbServer.value.trim(),
            dbName: f.dbName.value.trim(),
            dbUser: f.dbUser.value,
            dbPassword: f.dbPassword.value,
            locale: f.locale.value.trim(),
            dateOffset: Number(f.dateOffset.value) || 0,
            securityLevel: Number(f.securityLevel.value) || 0,
            licenseDistribution: Number(f.licenseDistribution.value),
            securityProfileName: f.securityProfileName.value,
            safeModeSecurityProfileName: f.safeModeSecurityProfileName.value,
            externalSessionManagerConnectionString: f.externalSessionManagerConnectionString.value,
            externalSessionManagerRequired: f.externalSessionManagerRequired.checked,
            reserveWorkingProcesses: f.reserveWorkingProcesses.checked,
            scheduledJobsDeny: f.scheduledJobsDeny.checked,
          };
          if (!infobase.name) {
            error.textContent = 'Укажите имя базы.';
            return false;
          }
          try {
            const base = `${clusterUrl(ctx.serverKey, ctx.clusterId)}/infobases`;
            if (creating) {
              await api('POST', base, { infobase, createDatabase: f.createDatabase.checked }, ctx);
              toast(`База ${infobase.name} создана`, 'ok');
            } else {
              const editCtx = { ...ctx, infobaseId: current.id };
              const url = base + '/' + current.id;
              let saved;
              try {
                saved = await api('PUT', url, infobase, editCtx);
              } catch (e) {
                if (e.code !== 'infobase_connections_active') throw e;
                const force = await confirmDialog('Активные соединения',
                  'У базы «' + current.name + '» есть активные соединения. Завершить её сеансы, отключить соединения и повторить сохранение?',
                  { okText: 'Отключить и сохранить', danger: true, rememberSize: false });
                if (!force) return false;
                saved = await api('PUT', url + '?force=true', infobase, editCtx);
              }
              updateNavInfobaseAccess(editCtx, saved);
              toast('Свойства базы сохранены', 'ok');
            }
            after();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
}

function dropInfobase(ctx, info) {
  if (!canOn(ctx, "Admin")) {
    toast('Удаление информационной базы доступно только администраторам кластера', 'error');
    return Promise.resolve(false);
  }
  return new Promise(resolve => {
    const mode = el('select', {},
      el('option', { value: 'KeepDatabase' }, 'Только удалить из кластера, базу данных оставить'),
      el('option', { value: 'ClearDatabase' }, 'Очистить базу данных'),
      el('option', { value: 'DropDatabase' }, 'Удалить базу данных в СУБД'));
    const account = el('input', { autocomplete: 'username', placeholder: state.me.name, required: true });
    const confirmName = el('input', { type: 'text', placeholder: info.name });
    const passInput = el('input', {
      type: 'password',
      placeholder: 'Пароль вашей учетной записи',
      autocomplete: 'current-password',
      style: 'width: 100%; box-sizing: border-box;'
    });
    const error = el('div', { class: 'modal-error', style: 'display: none; margin-bottom: 12px;' });
    const userName = state.me?.name || 'текущий администратор';

    openModal({
      title: `Удаление информационной базы ${info.name}`,
      body: [
        el('div', { class: 'alert-banner alert-banner-danger', style: 'margin-bottom: 14px;' },
          el('div', { class: 'alert-banner-content' },
            el('div', { class: 'alert-banner-title' }, icon('warn'), 'Внимание! Действие необратимо'),
            el('div', { style: 'font-size: 13px; line-height: 1.5;' },
              `Вы собираетесь удалить информационную базу «${info.name}». Для подтверждения введите имя базы и пароль вашей учетной записи (${userName}).`
            )
          )
        ),
        error,
        el('div', { class: 'form-grid' },
          ...formField('Что сделать с БД', mode),
          ...formField('Имя базы для подтверждения', confirmName),
          ...formField('Учётная запись', account),
          ...formField('Пароль администратора', passInput)
        ),
      ],
      buttons: [
        { text: 'Отмена', onClick: () => { resolve(false); return true; } },
        {
          text: 'Удалить базу',
          cls: 'btn-danger',
          onClick: async () => {
            if (confirmName.value !== info.name) {
              error.textContent = 'Имя информационной базы не совпадает.';
              error.style.display = 'block';
              confirmName.focus();
              return false;
            }
            if (!account.value.trim()) {
              error.textContent = 'Введите учётную запись.';
              error.style.display = 'block';
              account.focus();
              return false;
            }
            const password = passInput.value;
            if (!password) {
              error.textContent = 'Введите пароль вашей учетной записи для подтверждения.';
              error.style.display = 'block';
              passInput.focus();
              return false;
            }

            try {
              await api('DELETE', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/infobases/${ctx.infobaseId}?mode=${mode.value}`, { username: account.value.trim(), password }, ctx);
              toast(`База ${info.name} удалена`, 'ok');
              state.infobases.delete(cacheKey(ctx.serverKey, ctx.clusterId));
              resolve(true);
              select({ type: 'cluster', serverKey: ctx.serverKey, clusterId: ctx.clusterId, section: 'infobases' });
              return true;
            } catch (e) {
              error.textContent = e.message;
              error.style.display = 'block';
              return false;
            }
          },
        },
      ],
      onDismiss: () => resolve(false),
    });
  });
}

function parsePortRanges(text) {
  return text.split(/[,;\s]+/).filter(Boolean).map(part => {
    const [low, high] = part.split(/[:-]/).map(Number);
    if (!low || !(high || low) || low > (high || low) || (high || low) > 65535) throw new Error(`Некорректный диапазон портов: ${part}`);
    return { low, high: high || low };
  });
}

function workingServerForm(ctx, server, after) {
  const creating = !server;
  const current = server || {
    id: '00000000-0000-0000-0000-000000000000', name: '', agentHost: '', agentPort: 1540, portRanges: [{ low: 1560, high: 1591 }],
    clusterPort: 1541, mainServer: false, dedicateManagers: false, infobasesLimit: 8, connectionsLimit: 128, memoryLimit: 0,
    safeWorkingProcessesMemoryLimit: 0, safeCallMemoryLimit: 0, criticalTotalMemory: 0, temporaryAllowedTotalMemory: 0,
    temporaryAllowedTotalMemoryTimeLimit: 300,
  };
  const f = {
    name: el('input', { type: 'text', value: current.name }),
    agentHost: el('input', { type: 'text', value: current.agentHost, disabled: !creating }),
    agentPort: numberInput(current.agentPort),
    portRanges: el('input', { type: 'text', value: (current.portRanges || []).map(p => `${p.low}:${p.high}`).join(', ') }),
    clusterPort: numberInput(current.clusterPort),
    mainServer: el('input', { type: 'checkbox', checked: current.mainServer }),
    dedicateManagers: el('input', { type: 'checkbox', checked: current.dedicateManagers }),
    infobasesLimit: numberInput(current.infobasesLimit),
    connectionsLimit: numberInput(current.connectionsLimit),
    memoryLimit: numberInput(current.memoryLimit),
    safeWorkingProcessesMemoryLimit: numberInput(current.safeWorkingProcessesMemoryLimit),
    safeCallMemoryLimit: numberInput(current.safeCallMemoryLimit),
    criticalTotalMemory: numberInput(current.criticalTotalMemory),
    temporaryAllowedTotalMemory: numberInput(current.temporaryAllowedTotalMemory),
    temporaryAllowedTotalMemoryTimeLimit: numberInput(current.temporaryAllowedTotalMemoryTimeLimit),
  };
  const error = el('div', { class: 'modal-error' });
  openModal({
    title: creating ? 'Новый рабочий сервер' : `Рабочий сервер ${current.name}`,
    wide: true,
    body: [error, el('div', { class: 'form-grid' },
      ...formField('Описание', f.name),
      ...formField('Компьютер', f.agentHost),
      ...formField('IP порт агента', f.agentPort),
      ...formField('Диапазоны портов (1560:1591, …)', f.portRanges),
      ...formField('Порт главного менеджера', f.clusterPort),
      el('label', { class: 'check' }, f.mainServer, 'Центральный сервер'),
      el('label', { class: 'check' }, f.dedicateManagers, 'Менеджер под каждый сервис'),
      el('div', { class: 'section' }, 'Лимиты (байты, 0 — без ограничения)'),
      ...formField('ИБ на процесс', f.infobasesLimit),
      ...formField('Соединений на процесс', f.connectionsLimit),
      ...formField('Макс. объём памяти РП', f.memoryLimit),
      ...formField('Память, до которой сервер производителен', f.safeWorkingProcessesMemoryLimit),
      ...formField('Безопасный расход памяти за вызов', f.safeCallMemoryLimit),
      ...formField('Критический объём памяти', f.criticalTotalMemory),
      ...formField('Временно допустимый объём памяти', f.temporaryAllowedTotalMemory),
      ...formField('Интервал превышения, с', f.temporaryAllowedTotalMemoryTimeLimit))],
    buttons: [
      { text: 'Отмена' },
      {
        text: creating ? 'Добавить' : 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          try {
            const body = {
              ...current,
              name: f.name.value,
              agentHost: f.agentHost.value.trim(),
              agentPort: Number(f.agentPort.value),
              portRanges: parsePortRanges(f.portRanges.value),
              clusterPort: Number(f.clusterPort.value),
              mainServer: f.mainServer.checked,
              dedicateManagers: f.dedicateManagers.checked,
              infobasesLimit: Number(f.infobasesLimit.value),
              connectionsLimit: Number(f.connectionsLimit.value),
              memoryLimit: Number(f.memoryLimit.value),
              safeWorkingProcessesMemoryLimit: Number(f.safeWorkingProcessesMemoryLimit.value),
              safeCallMemoryLimit: Number(f.safeCallMemoryLimit.value),
              criticalTotalMemory: Number(f.criticalTotalMemory.value),
              temporaryAllowedTotalMemory: Number(f.temporaryAllowedTotalMemory.value),
              temporaryAllowedTotalMemoryTimeLimit: Number(f.temporaryAllowedTotalMemoryTimeLimit.value),
            };
            if (!body.agentHost) throw new Error('Укажите компьютер.');
            await api('POST', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/working-servers`, body, ctx);
            toast('Рабочий сервер сохранён', 'ok');
            after();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
}

async function deleteWorkingServer(ctx, server, after) {
  if (!state.me.isSuperAdmin) {
    toast('Удаление рабочего сервера доступно только администраторам сервиса', 'error');
    return;
  }
  const ok = await confirmWithPasswordDialog('Удаление рабочего сервера', `Удалить рабочий сервер ${server.name} (${server.agentHost}:${server.agentPort}) из кластера?`, { okText: 'Удалить рабочий сервер', danger: true });
  if (!ok) return;
  try {
    await api('DELETE', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/working-servers/${server.id}`, undefined, ctx);
    toast('Рабочий сервер удалён', 'ok');
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
  await after();
}

// ---------- Требования назначения функциональности ----------

async function assignmentRuleForm(ctx, row, allRows, after) {
  const creating = !row;
  const base = clusterUrl(ctx.serverKey, ctx.clusterId);
  let servers;
  try {
    servers = await api('GET', `${base}/working-servers`, undefined, ctx);
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
    return;
  }
  if (!servers.length) {
    toast('В кластере нет рабочих серверов', 'error');
    return;
  }
  const rule = row?.rule || { id: '00000000-0000-0000-0000-000000000000', objectType: '', infobaseName: '', ruleType: 'Auto', applicationExt: '', priority: 0 };
  const knownTypes = [...new Set((allRows || []).map(r => r.rule.objectType).filter(Boolean))];
  const listId = `object-types-${Date.now()}`;
  const f = {
    server: el('select', { disabled: !creating }, servers.map(s => el('option', { value: s.id, selected: s.id === row?.workingServerId }, `${s.name || s.agentHost} (${s.agentHost}:${s.agentPort})`))),
    objectType: el('input', { type: 'text', value: rule.objectType, placeholder: 'пусто — любой объект', list: listId }),
    infobaseName: el('input', { type: 'text', value: rule.infobaseName, placeholder: 'пусто — все базы' }),
    ruleType: el('select', {}, Object.entries(RULE_TYPES).map(([value, text]) => el('option', { value, selected: value === rule.ruleType }, text))),
    applicationExt: el('input', { type: 'text', value: rule.applicationExt }),
    priority: numberInput(rule.priority),
    position: numberInput(row ? row.position + 1 : 0),
  };
  const error = el('div', { class: 'modal-error' });
  openModal({
    title: creating ? 'Новое требование назначения' : 'Требование назначения',
    wide: true,
    body: [error, el('datalist', { id: listId }, knownTypes.map(t => el('option', { value: t }))), el('div', { class: 'form-grid' },
      ...formField('Рабочий сервер', f.server),
      ...formField('Тип объекта требования', f.objectType),
      ...formField('Имя информационной базы', f.infobaseName),
      ...formField('Тип требования', f.ruleType),
      ...formField('Значение дополнительного параметра', f.applicationExt),
      ...formField('Приоритет', f.priority),
      ...formField(creating ? '№ в списке (0 — в конец)' : '№ в списке', f.position)),
    el('div', { class: 'modal-note' }, 'Изменения вступают в силу после «Применить частично» или «Применить полностью».')],
    buttons: [
      { text: 'Отмена' },
      {
        text: creating ? 'Добавить' : 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          try {
            const number = Number(f.position.value);
            // Сервер принимает позицию с 0; -1 — в конец при создании, без перемещения при изменении.
            const position = creating
              ? (number > 0 ? number - 1 : -1)
              : (number < 1 || number - 1 === row.position ? -1 : number - 1);
            await api('POST', `${base}/assignment-rules`, {
              workingServerId: f.server.value,
              position,
              rule: {
                ...rule,
                objectType: f.objectType.value.trim(),
                infobaseName: f.infobaseName.value.trim(),
                ruleType: f.ruleType.value,
                applicationExt: f.applicationExt.value.trim(),
                priority: Number(f.priority.value),
              },
            }, ctx);
            toast('Требование сохранено', 'ok');
            after();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
}

async function deleteAssignmentRule(ctx, row, after) {
  if (!state.me.isSuperAdmin) {
    toast('Удаление требования доступно только администраторам сервиса', 'error');
    return;
  }
  const what = [row.rule.objectType || 'любой объект', row.rule.infobaseName || 'все базы'].join(', ');
  const ok = await confirmWithPasswordDialog('Удаление требования назначения', `Удалить требование (${what}) рабочего сервера ${row.workingServerName}?`, { okText: 'Удалить требование', danger: true });
  if (!ok) return;
  try {
    await api('DELETE', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/assignment-rules/${row.workingServerId}/${row.rule.id}`, undefined, ctx);
    toast('Требование удалено', 'ok');
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
  await after();
}

async function applyAssignmentRules(ctx, mode) {
  const full = mode === 'Full';
  const ok = await confirmDialog(full ? 'Применить полностью' : 'Применить частично',
    full
      ? 'Применить требования ко всем объектам кластера? Сеансы и соединения могут быть перераспределены между рабочими серверами.'
      : 'Применить требования только к новым объектам кластера?',
    { okText: 'Применить', danger: full });
  if (!ok) return;
  try {
    await api('POST', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/assignment-rules/apply`, { mode }, ctx);
    toast('Требования применены', 'ok');
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
}

// ---------- Профили безопасности ----------

function securityProfileForm(ctx, profile, after) {
  const creating = !profile;
  const current = profile || Object.fromEntries([['name', ''], ['description', ''], ...PROFILE_FLAGS.map(([k]) => [k, false]), ...PROFILE_TEXTS.map(([k]) => [k, ''])]);
  const name = el('input', { type: 'text', value: current.name, disabled: !creating });
  const description = el('input', { type: 'text', value: current.description });
  const flags = Object.fromEntries(PROFILE_FLAGS.map(([key]) => [key, el('input', { type: 'checkbox', checked: !!current[key] })]));
  const texts = Object.fromEntries(PROFILE_TEXTS.map(([key]) => [key, el('input', { type: 'text', value: current[key] || '' })]));
  const error = el('div', { class: 'modal-error' });
  openModal({
    title: creating ? 'Новый профиль безопасности' : `Профиль безопасности ${current.name}`,
    wide: true,
    body: [error, el('div', { class: 'form-grid' },
      ...formField('Имя', name),
      ...formField('Описание', description),
      ...PROFILE_FLAGS.map(([key, title]) => el('label', { class: 'check' }, flags[key], title)),
      el('div', { class: 'section' }, 'Расширение прав'),
      ...PROFILE_TEXTS.flatMap(([key, title]) => formField(title, texts[key]))),
    el('div', { class: 'modal-note' }, 'Списки разрешённых каталогов, COM-классов, внешних компонент, модулей, приложений и интернет-ресурсов профиля редактируются в стандартной консоли.')],
    buttons: [
      { text: 'Отмена' },
      {
        text: creating ? 'Создать' : 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          try {
            const body = { ...current, name: name.value.trim(), description: description.value };
            for (const [key] of PROFILE_FLAGS) body[key] = flags[key].checked;
            for (const [key] of PROFILE_TEXTS) body[key] = texts[key].value.trim();
            if (!body.name) throw new Error('Укажите имя профиля.');
            await api('PUT', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/security-profiles${creating ? '?create=true' : ''}`, body, ctx);
            toast('Профиль безопасности сохранён', 'ok');
            after();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
}

async function dropSecurityProfile(ctx, profile, after) {
  if (!state.me.isSuperAdmin) {
    toast('Удаление профиля безопасности доступно только администраторам сервиса', 'error');
    return;
  }
  const ok = await confirmWithPasswordDialog('Удаление профиля безопасности', `Удалить профиль безопасности ${profile.name}? Базы, которые его используют, останутся без профиля.`, { okText: 'Удалить профиль', danger: true });
  if (!ok) return;
  try {
    await api('DELETE', `${clusterUrl(ctx.serverKey, ctx.clusterId)}/security-profiles?name=${encodeURIComponent(profile.name)}`, undefined, ctx);
    toast('Профиль удалён', 'ok');
  } catch (e) {
    if (e.code !== 'cancelled') toast(e.message, 'error');
  }
  await after();
}

function editCluster(serverKey, info, after) {
  // Строго по id: findCluster без совпадения отдаёт первый кластер сервера, алиас ушёл бы чужому.
  const cluster = (findServer(serverKey)?.clusters || []).find(c => c.id.toLowerCase() === String(info.id).toLowerCase()) || null;
  const f = {
    alias: el('input', { type: 'text', value: cluster?.alias || '', placeholder: 'например: УПП, ERP, ЗУП ПРОД' }),
    aliasDescription: el('input', { type: 'text', value: cluster?.description || '', placeholder: 'комментарий, виден только в консоли' }),
    name: el('input', { type: 'text', value: info.name }),
    sessionFaultToleranceLevel: numberInput(info.sessionFaultToleranceLevel),
    loadBalancingMode: el('select', {},
      el('option', { value: '0', selected: info.loadBalancingMode !== 1 }, 'По производительности'),
      el('option', { value: '1', selected: info.loadBalancingMode === 1 }, 'По памяти')),
    securityLevel: numberInput(info.securityLevel),
    lifetimeLimit: numberInput(info.lifetimeLimit),
    maxMemorySize: numberInput(info.maxMemorySize),
    maxMemoryTimeLimit: numberInput(info.maxMemoryTimeLimit),
    errorsCountThreshold: numberInput(info.errorsCountThreshold),
    expirationTimeout: numberInput(info.expirationTimeout),
    killProblemProcesses: el('input', { type: 'checkbox', checked: info.killProblemProcesses }),
    killByMemoryWithDump: el('input', { type: 'checkbox', checked: info.killByMemoryWithDump }),
  };
  const error = el('div', { class: 'modal-error' });
  const ctx = { serverKey, clusterId: info.id };
  openModal({
    title: `Свойства кластера ${info.name}`,
    wide: true,
    body: [error, el('div', { class: 'form-grid' },
      ...formField('Алиас (имя в консоли)', f.alias),
      ...formField('Описание (в консоли)', f.aliasDescription),
      ...formField('Имя в кластере 1С', f.name),
      ...formField('Компьютер / порт', el('input', { type: 'text', value: `${info.host}:${info.port}`, disabled: true })),
      ...formField('Уровень отказоустойчивости', f.sessionFaultToleranceLevel),
      ...formField('Режим распределения нагрузки', f.loadBalancingMode),
      ...formField('Уровень безопасности', f.securityLevel),
      ...formField('Интервал перезапуска, с', f.lifetimeLimit),
      ...formField('Допустимый объём памяти, КБ', f.maxMemorySize),
      ...formField('Интервал превышения памяти, с', f.maxMemoryTimeLimit),
      ...formField('Допустимое отклонение ошибок, %', f.errorsCountThreshold),
      ...formField('Останавливать выключенные процессы через, с', f.expirationTimeout),
      el('label', { class: 'check' }, f.killProblemProcesses, 'Принудительно завершать проблемные процессы'),
      el('label', { class: 'check' }, f.killByMemoryWithDump, 'Выводить дамп при превышении памяти'))],
    buttons: [
      { text: 'Отмена' },
      {
        text: 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          try {
            await api('PUT', clusterUrl(serverKey, info.id), {
              ...info,
              name: f.name.value,
              sessionFaultToleranceLevel: Number(f.sessionFaultToleranceLevel.value),
              loadBalancingMode: Number(f.loadBalancingMode.value),
              securityLevel: Number(f.securityLevel.value),
              lifetimeLimit: Number(f.lifetimeLimit.value),
              maxMemorySize: Number(f.maxMemorySize.value),
              maxMemoryTimeLimit: Number(f.maxMemoryTimeLimit.value),
              errorsCountThreshold: Number(f.errorsCountThreshold.value),
              expirationTimeout: Number(f.expirationTimeout.value),
              killProblemProcesses: f.killProblemProcesses.checked,
              killByMemoryWithDump: f.killByMemoryWithDump.checked,
            }, ctx);
            if (cluster) cluster.name = f.name.value;
            const alias = f.alias.value.trim();
            const aliasDescription = f.aliasDescription.value.trim();
            if (alias !== (cluster?.alias || '') || aliasDescription !== (cluster?.description || '')) {
              if (alias) await api('PUT', `/api/cluster-aliases/${info.id}`, { alias, description: aliasDescription });
              else await api('DELETE', `/api/cluster-aliases/${info.id}`);
              if (cluster) {
                cluster.alias = alias || null;
                cluster.description = alias ? aliasDescription : null;
              }
              await loadTree();
              renderNav();
            }
            toast('Свойства кластера сохранены', 'ok');
            renderOverview();
            after();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
}

// ---------- Реестр серверов ----------

function editServerEntry(entry, after = null) {
  const creating = !entry;
  const groups = [...new Set([...(state.registry || []).map(e => e.group), ...state.tree.map(envOf)].map(g => (g || '').trim()).filter(Boolean))]
    .sort((a, b) => a.localeCompare(b, 'ru'));
  const listId = 'server-groups';
  const f = {
    host: el('input', { type: 'text', value: entry?.host || '', placeholder: 'имя или IP компьютера со службой RAS', autocomplete: 'off' }),
    port: numberInput(entry?.port || 1545),
    group: el('input', { type: 'text', value: entry?.group || '', placeholder: 'PROD, DEV…', list: listId, autocomplete: 'off' }),
    description: el('input', { type: 'text', value: entry?.description || '', placeholder: 'показывается вместо адреса в таблицах и дереве' }),
  };
  const error = el('div', { class: 'modal-error' });
  const probe = el('div', { class: 'probe-result' }, 'Перед сохранением можно проверить, что RAS отвечает и какие кластеры на нём есть.');
  const body = () => ({ host: f.host.value.trim(), port: Number(f.port.value), description: f.description.value.trim(), group: f.group.value.trim() });

  const test = async () => {
    error.textContent = '';
    probe.className = 'probe-result';
    probe.textContent = 'Подключение…';
    try {
      const node = await api('POST', '/api/registry/test', body());
      if (node.error) {
        probe.className = 'probe-result error';
        probe.textContent = `RAS не отвечает: ${node.error}`;
        return;
      }
      probe.className = 'probe-result ok';
      probe.replaceChildren(
        el('div', {}, `RAS отвечает${node.agentVersion ? `, агент ${node.agentVersion}` : ''}. Кластеров: ${node.clusters.length}`),
        ...node.clusters.map(c => el('div', { class: 'probe-cluster' }, `${c.name} — ${c.host}:${c.port}`)));
    } catch (e) {
      probe.className = 'probe-result error';
      probe.textContent = e.message;
    }
  };

  openModal({
    title: creating ? 'Новый сервер RAS' : `Сервер ${entry.key}`,
    body: [
      error,
      el('div', { class: 'form-grid' },
        ...formField('Адрес RAS', f.host),
        ...formField('Порт RAS', f.port),
        ...formField('Среда', f.group),
        ...formField('Описание', f.description)),
      el('datalist', { id: listId }, groups.map(g => el('option', { value: g }))),
      entry?.discovered ? el('div', { class: 'modal-note' }, 'Сервер найден обнаружением (Console:Discovery). Изменения сохранятся, повторное обнаружение их не перезапишет.') : null,
      probe,
    ],
    buttons: [
      { text: 'Отмена' },
      { text: 'Проверить подключение', onClick: async () => { await test(); return false; } },
      {
        text: 'Сохранить',
        cls: 'btn-accent',
        default: true,
        onClick: async () => {
          try {
            if (creating) await api('POST', '/api/registry', body());
            else await api('PUT', `/api/registry/${encodeURIComponent(entry.key)}`, body());
            toast('Сервер сохранён', 'ok');
            await loadTree();
            await loadRegistry();
            after?.();
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        },
      },
    ],
  });
  setTimeout(() => (creating ? f.host : f.description).focus(), 30);
}

let auditRequest = 0;
async function openAudit() {
  renderNav();
  const request = ++auditRequest;
  state.refreshCurrent = openAudit;
  setBreadcrumbs();
  const panel = el('section', { class: 'card operations-page' },
    el('header', { class: 'operations-heading' }, el('h1', {}, 'Журнал действий'),
      el('span', {}, 'Последние 1 000 событий'),
      el('button', { class: 'btn', onclick: openAudit }, 'Обновить')));
  const message = el('p', { role: 'status' }, 'Загрузка событий…');
  panel.append(message);
  setContent(panel);
  try {
    const entries = await api('GET', '/api/audit?limit=1000');
    const grid = new DataGrid({
      id: 'audit',
      rowKey: r => `${r.timestamp}|${r.user}|${r.action}|${r.target}`,
      columns: [
        { key: 'timestamp', title: 'Время', fmt: fmtDate },
        { key: 'user', title: 'Пользователь' },
        { key: 'action', title: 'Действие', fmt: a => ({ 'auth-login': 'Вход', 'cluster-update': 'Изменение кластера', 'agent-restart': 'Перезапуск агента', 'agent-restart-clear-cache': 'Перезапуск с очисткой кэша', 'infobase-drop': 'Удаление базы', view: 'Просмотр' })[a] || a },
        { key: 'target', title: 'Объект' },
        { key: 'details', title: 'Подробности' },
        { key: 'success', title: 'Успешно', fmt: fmtBool },
      ],
    });
    grid.setRows(entries);
    if (request === auditRequest && panel.isConnected) message.replaceWith(grid.element);
  } catch (e) {
    message.textContent = e.message;
  }
}

async function restartDialog(key) {
  const url = '/api/servers/' + encodeURIComponent(key) + '/agents';
  const service = el('select', {});
  const mode = el('select', {},
    el('option', { value: 'normal' }, 'Без очистки серверного кэша'),
    el('option', { value: 'clear' }, 'С очисткой серверного кэша (snccntx) и резервной копией'));
  const status = el('div', { role: 'status' });
  const retry = el('button', { class: 'btn', type: 'button', onclick: discover }, 'Повторить поиск служб');
  async function discover() {
    retry.hidden = true;
    service.disabled = true;
    status.textContent = 'Поиск работающих служб 1С…';
    try {
      const agents = await api('GET', url);
      if (!agents.length) throw new Error('Работающих служб агента 1С нет');
      service.replaceChildren(...agents.map(a => el('option', { value: a.name }, a.name + ' · порт ' + a.port)));
      service.disabled = false;
      status.textContent = '';
    } catch (e) {
      status.textContent = 'Не удалось получить службы. ' + e.message;
      retry.hidden = false;
    }
  }
  const user = el('input', { autocomplete: 'username', placeholder: state.me.name });
  const pass = el('input', { type: 'password', autocomplete: 'current-password' });
  const error = el('div', { class: 'error', role: 'alert' });
  openModal({
    title: 'Перезапуск службы · ' + key,
    body: [
      el('p', {}, 'Сеансы всех кластеров выбранного агента будут прерваны.'),
      el('div', { class: 'form-grid' },
        ...formField('Агент 1С', service),
        ...formField('Режим', mode),
        ...formField('Учётная запись', user),
        ...formField('Пароль', pass)),
      status, retry, error],
    buttons: [{ text: 'Отмена' }, { text: 'Перезапустить', cls: 'btn-danger', onClick: async () => {
      if (!service.value) { error.textContent = 'Выберите работающую службу'; return false; }
      if (!user.value.trim() || !pass.value) { error.textContent = 'Введите учётную запись и пароль'; return false; }
      try {
        error.textContent = 'Перезапуск службы…';
        await api('POST', url, { username: user.value.trim(), password: pass.value, name: service.value, clearCache: mode.value === 'clear' });
        toast('Служба запущена', 'ok');
        loadTree();
        return true;
      } catch (e) { error.textContent = e.message; return false; }
      finally { pass.value = ''; }
    }}],
  });
  discover();
}

// ---------- Быстрый переход (Ctrl+K) ----------
// Одна строка поиска по всему: серверы, кластеры, информационные базы, разделы кластеров и виды обзора.

let paletteState = null;

function paletteItems() {
  const items = [];
  const views = [
    ['clusters', 'Кластеры', 'cluster'],
    ['infobases', 'Информационные базы', 'database'],
    ['keys', 'Лицензии', 'key'],
    ['repositories', 'Хранилища 1С', 'source'],
  ];
  if (state.me.isSuperAdmin) views.push(['registry', 'Серверы RAS', 'server']);
  for (const [view, title, ico] of views) {
    if (!canOpenView(view)) continue;
    items.push({ group: 'Обзор', ico, title, sub: 'все серверы', haystack: title, run: () => openView(view) });
  }
  for (const node of state.tree) {
    const serverKey = node.server.key;
    const env = envOf(node);
    items.push({
      group: 'Серверы', ico: 'server', title: serverTitle(node),
      sub: [env, serverKey !== serverTitle(node) ? serverKey : '', node.agentVersion].filter(Boolean).join(' · '),
      haystack: `${serverTitle(node)} ${serverKey} ${env}`,
      run: () => select({ type: 'server', serverKey }),
    });
    for (const cluster of node.clusters) {
      const where = `${cluster.host}:${cluster.port}`;
      const clusterDisplay = cluster.alias || cluster.name;
      const clusterSub = [env, cluster.alias ? `${cluster.name} · ${where}` : where].filter(Boolean).join(' · ');
      items.push({
        group: 'Кластеры', ico: 'cluster', title: clusterDisplay, sub: clusterSub,
        haystack: `${clusterDisplay} ${cluster.name} ${where} ${serverKey} ${env}`,
        run: () => select({ type: 'cluster', serverKey, clusterId: cluster.id, section: 'sessions' }),
      });
      for (const [section, title] of SECTIONS.filter(([s]) => !cluster.infobasesOnly && PRIMARY_SECTIONS.has(s))) {
        items.push({
          group: 'Разделы кластеров', ico: SECTION_ICONS[section] || 'cluster', title: `${title}: ${clusterDisplay}`, sub: where,
          haystack: `${title} ${clusterDisplay} ${cluster.name} ${where}`, secondary: true,
          run: () => select({ type: 'cluster', serverKey, clusterId: cluster.id, section }),
        });
      }
      for (const ib of state.infobases.get(cacheKey(serverKey, cluster.id)) || []) {
        items.push({
          group: 'Информационные базы', ico: 'database', title: ib.name,
          // Сначала сервер и кластер: одноимённые базы на разных серверах иначе не различить, описание обрезается первым.
          sub: [env, serverTitle(node), clusterDisplay, ib.description].filter(Boolean).join(' · '),
          haystack: `${ib.name} ${ib.description || ''} ${clusterDisplay} ${cluster.name} ${env}`,
          run: () => select({ type: 'infobase', serverKey, clusterId: cluster.id, infobaseId: ib.id, infobaseName: ib.name }),
        });
      }
    }
  }
  for (const repo of httpsRepositoryItems()) {
    items.push({
      group: 'Хранилища 1С', ico: 'source', title: repo.name,
      sub: [repo.platform, preferredRepoAddress(repo)].filter(Boolean).join(' · '),
      haystack: `${repo.name} ${repo.platform} ${preferredRepoAddress(repo)}`,
      run: () => { openView('repositories'); showRepositoryDetail(repo); },
    });
  }
  return items;
}

/** Оценка совпадения: начало строки > начало слова > подстрока > все слова запроса где-то в тексте. */
function paletteScore(item, words) {
  if (!words.length) return item.secondary ? 0 : 1;
  const title = item.title.toLowerCase();
  const hay = item.haystack.toLowerCase();
  if (!words.every(w => hay.includes(w))) return 0;
  const first = words[0];
  let score = 1;
  if (title.startsWith(first)) score += 6;
  else if (title.includes(` ${first}`) || title.includes(`_${first}`)) score += 4;
  else if (title.includes(first)) score += 2;
  if (item.group === 'Информационные базы') score += 0.5;
  if (item.secondary) score -= 1.5;
  return score;
}

function highlight(text, word) {
  const i = word ? text.toLowerCase().indexOf(word) : -1;
  if (i < 0) return [text];
  return [text.slice(0, i), el('mark', {}, text.slice(i, i + word.length)), text.slice(i + word.length)];
}

function openPalette() {
  if (paletteState) return;
  hideContextMenu();
  const input = el('input', { type: 'search', placeholder: 'Сервер, кластер, база, раздел…', autocomplete: 'off', spellcheck: 'false' });
  const list = el('div', { class: 'palette-list', role: 'listbox' });
  const loadingNote = el('span', {});
  const backdrop = el('div', { class: 'modal-backdrop palette-backdrop' },
    el('div', { class: 'palette', role: 'dialog', 'aria-label': 'Быстрый переход' },
      el('div', { class: 'palette-input-row' }, icon('search', 'icon-lg'), input, el('kbd', {}, 'Esc')),
      list,
      el('div', { class: 'palette-foot' },
        el('span', {}, el('kbd', {}, '↑'), ' ', el('kbd', {}, '↓'), ' выбор'),
        el('span', {}, el('kbd', {}, 'Enter'), ' открыть'),
        loadingNote)));
  const all = paletteItems();
  paletteState = { backdrop, input, list, items: [], active: 0 };

  if (state.infobasesLoading) loadingNote.textContent = 'списки баз ещё загружаются…';

  const render = () => {
    const words = input.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
    const scored = all.map(item => ({ item, score: paletteScore(item, words) })).filter(x => x.score > 0);
    scored.sort((a, b) => b.score - a.score || compareNaturalRu(a.item.title, b.item.title));
    const shown = scored.slice(0, 60).map(x => x.item);
    paletteState.items = shown;
    paletteState.active = Math.min(paletteState.active, Math.max(0, shown.length - 1));
    if (!shown.length) {
      list.replaceChildren(el('div', { class: 'palette-empty' }, 'Ничего не найдено'));
      return;
    }
    // Порядок групп — по первому (лучшему) совпадению в группе.
    const groups = new Map();
    shown.forEach((item, index) => {
      if (!groups.has(item.group)) groups.set(item.group, []);
      groups.get(item.group).push([item, index]);
    });
    const nodes = [];
    for (const [group, entries] of groups) {
      nodes.push(el('div', { class: 'palette-group' }, group));
      for (const [item, index] of entries) {
        nodes.push(el('div', {
          class: `palette-item${index === paletteState.active ? ' active' : ''}`,
          role: 'option',
          dataset: { index: String(index) },
          onmousemove: () => { if (paletteState.active !== index) { paletteState.active = index; markActive(); } },
          onclick: () => runPaletteItem(index),
        }, icon(item.ico), el('span', { class: 'palette-title' }, highlight(item.title, words[0])), item.sub ? el('span', { class: 'palette-sub' }, item.sub) : null));
      }
    }
    list.replaceChildren(...nodes);
  };

  const markActive = () => {
    list.querySelectorAll('.palette-item').forEach(node => node.classList.toggle('active', Number(node.dataset.index) === paletteState.active));
    list.querySelector('.palette-item.active')?.scrollIntoView({ block: 'nearest' });
  };

  input.addEventListener('input', () => { paletteState.active = 0; render(); });
  input.addEventListener('keydown', e => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      const count = paletteState.items.length;
      if (!count) return;
      paletteState.active = (paletteState.active + (e.key === 'ArrowDown' ? 1 : -1) + count) % count;
      markActive();
    } else if (e.key === 'Enter') {
      e.preventDefault();
      runPaletteItem(paletteState.active);
    } else if (e.key === 'Escape') {
      e.preventDefault();
      closePalette();
    }
  });
  backdrop.addEventListener('mousedown', e => { if (e.target === backdrop) closePalette(); });

  render();
  $('#modalRoot').append(backdrop);
  input.focus();
}

function runPaletteItem(index) {
  const item = paletteState?.items[index];
  if (!item) return;
  closePalette();
  item.run();
}

function closePalette() {
  if (!paletteState) return;
  paletteState.backdrop.remove();
  paletteState = null;
}

// ---------- Тема и горячие клавиши ----------

function applyTheme(theme) {
  document.documentElement.dataset.theme = theme;
  storage.set('ui:theme', theme);
  const button = $('#btnTheme');
  if (button) {
    button.replaceChildren(icon(theme === 'dark' ? 'sun' : 'moon'), theme === 'dark' ? 'Светлая тема' : 'Тёмная тема');
  }
  document.querySelector('meta[name="theme-color"]')?.setAttribute('content', theme === 'dark' ? '#262c37' : '#1f252e');
}

function isTyping(e) {
  const t = e.target;
  return t instanceof HTMLElement && (t.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName));
}

document.addEventListener('keydown', e => {
  // Ctrl+K / Ctrl+P — быстрый переход, работает и из полей ввода.
  if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.code === 'KeyK' || e.code === 'KeyP')) {
    e.preventDefault();
    if (paletteState) closePalette(); else if (!document.querySelector('.modal-backdrop, dialog[open]')) openPalette();
    return;
  }
  if (e.ctrlKey || e.metaKey || e.altKey || isTyping(e) || document.querySelector('.modal-backdrop, dialog[open]')) return;
  if (e.key === '/') {
    // Фильтр текущей таблицы
    const box = document.querySelector('#content .grid-toolbar input[type="search"]');
    if (box) { e.preventDefault(); box.focus(); box.select(); }
  } else if (e.code === 'KeyR') {
    e.preventDefault();
    runRefresh();
  } else if (e.key === 'Escape') {
    closeAllOverlays();
  }
});

// ---------- Запуск ----------

function scheduleAutoRefresh() {
  clearInterval(state.refreshTimer);
  const seconds = Number($('#autoRefresh').value);
  storage.set('autoRefreshV2', seconds);
  if (seconds > 0) {
    state.refreshTimer = setInterval(() => {
      if (document.hidden || document.querySelector('.modal-backdrop, dialog[open]')) return;
      runRefresh(true);
    }, seconds * 1000);
  }
}

async function loadAbout() {
  try {
    const about = await api('GET', '/api/about');
    $('#versionTag').textContent = `v${about.version}`;
    const [y, m, d] = (about.buildDate || '').split('-');
    $('#buildDate').textContent = d ? `${d}.${m}.${y}` : '—';
    $('#versionPill').title = `Версия ${about.version}, сборка ${about.buildDate || 'неизвестна'}`;
  } catch {
    // Версия — справочная информация, её отсутствие не мешает работе.
  }
}

function setupUserBadge() {
  const badge = $('#userBadge');
  if (!badge) return;

  if (!state.me?.isAuthenticated || state.me?.role === 'None') {
    badge.title = 'Вход в консоль';
    badge.replaceChildren(
      el('button', {
        type: 'button',
        class: 'btn-logout',
        id: 'btnLoginHeader',
        style: 'color: var(--text-primary); border-color: var(--line);'
      },
        el('span', { class: 'material-symbols-outlined icon' }, 'login'),
        el('span', null, 'Войти')
      )
    );
    $('#btnLoginHeader')?.addEventListener('click', () => showLoginModal());
    return;
  }

  const roleNames = { Admin: 'Администратор', Operator: 'Разработчик', Viewer: 'Только просмотр', None: 'Без доступа' };
  const roleClass = state.me.isSuperAdmin ? 'admin' : (state.me.role ? state.me.role.toLowerCase() : 'viewer');
  const roleText = state.me.isSuperAdmin ? 'Администратор' : (roleNames[state.me.role] || state.me.role);
  const rawName = state.me.displayName || state.me.name || 'Пользователь';
  const shortName = rawName.includes('\\') ? rawName.split('\\').pop() : rawName;
  const initials = shortName.replace(/[^\p{L}\p{N}]+/gu, ' ').trim().split(' ').map(w => w[0]).join('').slice(0, 2).toUpperCase() || '?';

  const profile = $('#accountTrigger');
  profile.textContent = initials;
  profile.title = `${shortName} · ${roleText}`;
  profile.setAttribute('aria-label', `Профиль: ${shortName}`);
  badge.title = profile.title;
  badge.replaceChildren(
    el('span', { class: 'user-name', title: state.me.name || shortName }, shortName),
    el('span', { class: `role-tag ${roleClass}` }, roleText),
    el('button', {
      type: 'button',
      class: 'btn-logout',
      id: 'btnLogout',
      title: 'Завершить сеанс в консоли'
    },
      el('span', { class: 'material-symbols-outlined icon' }, 'logout'),
      el('span', null, 'Выйти')
    )
  );

  $('#btnLogout')?.addEventListener('click', async () => {
    try {
      await api('POST', '/api/auth/logout', {});
    } catch { /* reload either way */ }
    location.reload();
  });

  document.body.classList.toggle('role-admin', state.me.role === 'Admin');
  document.body.classList.toggle('role-superadmin', !!state.me.isSuperAdmin);
  document.body.classList.toggle('role-operator', state.me.role === 'Operator');
}

let loginAnimRunning = false;
let loginAnimRaf = null;

function initLoginAnimation() {
  const canvas = $('#loginAnimCanvas');
  const modal = $('#loginModal');
  if (!canvas || !modal) return;
  if (loginAnimRunning) return;

  const ctx = canvas.getContext('2d');
  if (!ctx) return;

  let width = (canvas.width = window.innerWidth);
  let height = (canvas.height = window.innerHeight);

  const onResize = () => {
    width = canvas.width = window.innerWidth;
    height = canvas.height = window.innerHeight;
  };
  window.addEventListener('resize', onResize);

  const count = Math.min(40, Math.max(16, Math.floor((width * height) / 32000)));
  const nodes = [];
  for (let i = 0; i < count; i++) {
    nodes.push({
      x: Math.random() * width,
      y: Math.random() * height,
      vx: (Math.random() - 0.5) * 0.45,
      vy: (Math.random() - 0.5) * 0.45,
      r: Math.random() * 2 + 1.2,
      pulse: Math.random() * Math.PI * 2,
    });
  }

  loginAnimRunning = true;

  function loop() {
    if (modal.classList.contains('hidden')) {
      loginAnimRunning = false;
      window.removeEventListener('resize', onResize);
      return;
    }

    ctx.clearRect(0, 0, width, height);

    for (const node of nodes) {
      node.x += node.vx;
      node.y += node.vy;
      node.pulse += 0.025;

      if (node.x < 0 || node.x > width) node.vx *= -1;
      if (node.y < 0 || node.y > height) node.vy *= -1;

      const alpha = 0.3 + 0.2 * Math.sin(node.pulse);
      ctx.beginPath();
      ctx.arc(node.x, node.y, node.r, 0, Math.PI * 2);
      ctx.fillStyle = `rgba(148, 163, 184, ${alpha})`;
      ctx.fill();
    }

    const maxDist = 125;
    for (let i = 0; i < nodes.length; i++) {
      for (let j = i + 1; j < nodes.length; j++) {
        const dx = nodes[i].x - nodes[j].x;
        const dy = nodes[i].y - nodes[j].y;
        const dist = Math.sqrt(dx * dx + dy * dy);
        if (dist < maxDist) {
          const lineAlpha = (1 - dist / maxDist) * 0.14;
          ctx.beginPath();
          ctx.moveTo(nodes[i].x, nodes[i].y);
          ctx.lineTo(nodes[j].x, nodes[j].y);
          ctx.strokeStyle = `rgba(148, 163, 184, ${lineAlpha})`;
          ctx.lineWidth = 1;
          ctx.stroke();
        }
      }
    }

    loginAnimRaf = requestAnimationFrame(loop);
  }

  loginAnimRaf = requestAnimationFrame(loop);
}

let loginInited = false;
function showLoginModal(initialError = '') {
  const modal = $('#loginModal');
  if (!modal) return;
  const form = $('#loginForm');
  const usernameInput = $('#loginUsername');
  const passwordInput = $('#loginPassword');
  const errorDiv = $('#loginError');
  const submitBtn = $('#btnSubmitLogin');

  if (initialError) {
    errorDiv.textContent = initialError;
    errorDiv.classList.remove('hidden');
  } else {
    errorDiv.textContent = '';
    errorDiv.classList.add('hidden');
  }

  modal.classList.remove('hidden');
  initLoginAnimation();
  setTimeout(() => usernameInput.focus(), 50);

  if (!loginInited) {
    loginInited = true;
    form.addEventListener('submit', async e => {
      e.preventDefault();
      const username = usernameInput.value.trim();
      const password = passwordInput.value;
      if (!username || !password) {
        errorDiv.textContent = 'Укажите логин и пароль';
        errorDiv.classList.remove('hidden');
        return;
      }

      submitBtn.disabled = true;
      submitBtn.textContent = 'Проверка…';
      errorDiv.textContent = '';
      errorDiv.classList.add('hidden');

      try {
        const res = await api('POST', '/api/auth/login', { username, password });
        state.me = res;
        modal.classList.add('hidden');
        passwordInput.value = '';
        setupUserBadge();
        await continueInitAfterAuth();
      } catch (err) {
        errorDiv.textContent = err.message || 'Ошибка авторизации';
        errorDiv.classList.remove('hidden');
        passwordInput.focus();
      } finally {
        submitBtn.disabled = false;
        submitBtn.textContent = 'Войти';
      }
    });
  }
}

// ---------- Управление алиасами кластеров ----------

function editClusterAlias(cluster, after = null) {
  if (!state.me.isSuperAdmin) {
    toast('Переименование и настройка описания кластера доступны только администраторам сервиса', 'error');
    return;
  }
  const aliasInput = el('input', {
    type: 'text',
    value: cluster.alias || '',
    placeholder: 'например: УПП, ERP, ЗУП ПРОД, Бухгалтерия',
    autofocus: true
  });
  const descInput = el('input', {
    type: 'text',
    value: cluster.description || '',
    placeholder: 'например: Основной продуктивный контур (ЗУП 1)',
  });
  const error = el('div', { class: 'modal-error' });

  openModal({
    title: `Имя кластера (алиас): ${cluster.name}`,
    body: [
      error,
      el('div', { class: 'modal-note' },
        'Задайте понятное имя один раз — оно заменит техническое «Локальный кластер» во всех таблицах, дереве подключений и карточках баз.'),
      el('div', { class: 'form-grid' },
        ...formField('Понятное имя (алиас)', aliasInput),
        ...formField('Описание (комментарий)', descInput)),
      el('div', { class: 'modal-note muted', style: 'margin-top: 10px; font-size: 11.5px;' },
        `Кластер 1С: ${cluster.name} · Компьютер: ${cluster.host}:${cluster.port}`),
    ],
    buttons: [
      { text: 'Отмена' },
      cluster.alias ? {
        text: 'Сбросить алиас',
        cls: 'btn-ghost',
        onClick: async () => {
          try {
            await api('DELETE', `/api/cluster-aliases/${cluster.id}`);
            cluster.alias = null;
            cluster.description = null;
            toast('Алиас кластера сброшен', 'ok');
            await loadTree();
            renderNav();
            if (after) {
              try { after(); } catch (err) { console.warn(err); }
            }
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        }
      } : null,
      {
        text: 'Сохранить',
        cls: 'btn-accent',
        onClick: async () => {
          const aliasVal = aliasInput.value.trim();
          if (!aliasVal) {
            error.textContent = 'Укажите понятное имя или нажмите "Сбросить алиас".';
            return false;
          }
          try {
            const descVal = descInput.value.trim();
            await api('PUT', `/api/cluster-aliases/${cluster.id}`, { alias: aliasVal, description: descVal });
            cluster.alias = aliasVal;
            cluster.description = descVal;
            toast('Имя и описание кластера сохранены', 'ok');
            await loadTree();
            renderNav();
            if (after) {
              try { after(); } catch (err) { console.warn(err); }
            }
            return true;
          } catch (e) {
            error.textContent = e.message;
            return false;
          }
        }
      }
    ].filter(Boolean),
  });
}

/** Удаление/разрегистрация кластера 1С с центрального сервера с подтверждением. */
async function confirmDeleteCluster(serverKey, cluster, count = null) {
  if (!state.me.isSuperAdmin) {
    toast('Удаление кластера доступно только администраторам сервиса', 'error');
    return;
  }
  if (!cluster || !serverKey) return;
  const clusterName = cluster.alias ? `${cluster.alias} (${cluster.name})` : cluster.name;
  let message;

  if (count === 0) {
    message = `Вы действительно хотите удалить пустой кластер «${clusterName}» (порт ${cluster.port || '—'}, ID: ${cluster.id})?\n\nКластер не содержит информационных баз и будет отвязан от центрального сервера 1С (${serverKey}).`;
  } else if (count > 0) {
    message = `ВНИМАНИЕ: В кластере «${clusterName}» зарегистрировано информационных баз: ${count}!\n\nУдаление кластера отвяжет его от центрального сервера 1С (${serverKey}). Все рабочие серверы и процессы кластера будут разрегистрированы.\n\nВы уверены, что хотите продолжить?`;
  } else {
    message = `Вы уверены, что хотите отвязать и удалить кластер «${clusterName}» с центрального сервера ${serverKey}?`;
  }

  const ok = await confirmWithPasswordDialog('Удаление кластера 1С', message, {
    okText: 'Удалить кластер',
    danger: true,
  });
  if (!ok) return;

  setStatus(`Удаление кластера «${clusterName}»…`);
  try {
    await api('DELETE', `/api/servers/${encodeURIComponent(serverKey)}/clusters/${cluster.id}`);
    toast(`Кластер «${clusterName}» успешно удален`, 'ok');

    const cKey = cacheKey(serverKey, cluster.id);
    state.infobases.delete(cKey);
    state.infobaseErrors.delete(cKey);
    if (state.dbmsChecks) state.dbmsChecks.delete(cKey);

    if (state.selected?.type === 'cluster' && state.selected.clusterId === cluster.id) {
      select({ type: 'server', serverKey });
    }

    await loadTree();
    renderNav();
    renderOverview();
    if (!state.selected) renderHome();
  } catch (err) {
    showError(err.message || 'Не удалось удалить кластер');
  } finally {
    setStatus('');
  }
}

// ---------- Управление доступом Active Directory к кластерам ----------

async function openAccessRulesModal() {
  if (!state.me.isSuperAdmin || $('#developerAccessDialog')) return;

  let panel, revision;
  let saving = false;
  const message = el('p', { class: 'console-dialog-status', role: 'status' });
  const errorBox = el('p', { class: 'console-dialog-error', role: 'alert' });
  const body = el('div', { class: 'console-dialog-body' });
  const button = (text, cls, onclick) => el('button', { type: 'button', class: cls, onclick }, text);
  const close = el('button', { id: 'accessClose', type: 'button', class: 'btn btn-ghost',
    'aria-label': 'Закрыть', title: 'Закрыть', autofocus: true, onclick: requestClose }, icon('close'));
  const discard = button('Выйти без сохранения', 'btn btn-danger', () => dialog.close());
  discard.hidden = true;
  const save = button('Сохранить', 'btn btn-accent', saveChanges);
  save.disabled = true;
  const dialog = el('dialog', { id: 'developerAccessDialog', class: 'console-dialog access-dialog',
    'aria-labelledby': 'developerAccessTitle' },
    el('div', { class: 'console-dialog-header' },
      el('h2', { id: 'developerAccessTitle' }, 'Доступ разработчиков'), close),
    body,
    el('div', { class: 'console-dialog-footer' },
      el('div', { class: 'console-dialog-messages' }, errorBox, message),
      discard, save));

  function requestClose() {
    if (saving) return;
    if (panel?.pending().length) {
      message.textContent = 'Есть несохранённые изменения';
      discard.hidden = false;
      discard.focus();
      return;
    }
    dialog.close();
  }

  function updatePending() {
    const changes = panel.pending();
    const people = new Set(changes.map(change => change.userSid)).size;
    discard.hidden = true;
    save.disabled = saving || !changes.length;
    message.textContent = changes.length ? `Изменений: ${changes.length} · Пользователей: ${people}` : '';
  }

  async function saveChanges() {
    const changes = panel.pending();
    if (saving || !changes.length) return;
    saving = true;
    panel.element.inert = true;
    close.disabled = true;
    updatePending();
    message.textContent = 'Сохранение…';
    errorBox.textContent = '';
    let saved = false;
    try {
      const result = await api('PUT', '/api/access-rules/developers', { revision, changes });
      revision = result.revision;
      panel.commit(changes);
      saved = true;
    } catch (error) {
      errorBox.textContent = error.message || 'Не удалось сохранить доступ.';
    } finally {
      saving = false;
      close.disabled = false;
      panel.element.inert = false;
      updatePending();
      if (saved) {
        message.textContent = 'Доступ сохранён';
        close.focus();
      } else {
        save.focus();
      }
    }
  }

  async function load() {
    message.textContent = 'Загрузка назначений…';
    errorBox.textContent = '';
    const restoreFocus = body.contains(document.activeElement);
    if (restoreFocus) close.focus();
    body.replaceChildren();
    try {
      const doc = await api('GET', '/api/access-rules');
      if (!dialog.open) return;
      const clusters = state.tree.flatMap(node => node.clusters.map(cluster => ({
        id: cluster.id, name: cluster.name, alias: cluster.alias,
        serverKey: node.server.key, env: envOf(node), address: clusterAddress(cluster)
      })));
      revision = doc.revision;
      panel = createDeveloperAccessPanel(doc.rules, clusters, updatePending);
      body.append(panel.element);
      message.textContent = '';
      await panel.load();
    } catch (error) {
      if (!dialog.open) return;
      message.textContent = '';
      errorBox.textContent = error.message || 'Не удалось получить назначения.';
      body.append(button('Повторить загрузку', 'btn', load));
    }
  }

  dialog.addEventListener('cancel', event => {
    event.preventDefault();
    requestClose();
  });
  dialog.addEventListener('close', () => dialog.remove(), { once: true });
  document.body.append(dialog);
  dialog.showModal();
  await load();
}

function createDeveloperAccessPanel(rules, clusters, onChange) {
  const baseline = new Map();
  const draft = new Map();
  const baseGrants = new Map();
  const clusterKey = (serverKey, id) => JSON.stringify([serverKey.toLowerCase(), id.toLowerCase()]);
  const options = new Map(clusters.map(cluster => [clusterKey(cluster.serverKey, cluster.id), cluster]));
  const nameOf = cluster => cluster.alias || cluster.name;
  for (const rule of rules) {
    if (!rule.userSid || rule.servers?.length !== 1 || rule.clusters?.length !== 1) continue;
    const sid = rule.userSid.toLowerCase();
    if (rule.infobaseId) {
      baseGrants.set(sid, (baseGrants.get(sid) || 0) + 1);
      continue;
    }
    const key = clusterKey(rule.servers[0], rule.clusters[0]);
    if (!baseline.has(sid)) baseline.set(sid, new Map());
    baseline.get(sid).set(key, rule);
    if (!options.has(key)) {
      options.set(key, { id: rule.clusters[0], serverKey: rule.servers[0],
        name: rule.name?.split(' · ')[1] || rule.clusters[0], unavailable: true });
    }
  }

  const compareClusters = (a, b) => compareNaturalRu(nameOf(a), nameOf(b)) || a.serverKey.localeCompare(b.serverKey);
  const orderedClusters = [...options].sort(([, a], [, b]) => compareClusters(a, b));
  const environments = [...new Set(clusters.map(cluster => cluster.env).filter(Boolean))].sort();
  const matches = (query, ...terms) => terms.some(term => (term || '').toLowerCase().includes(query));
  const queryOf = input => input.value.trim().toLowerCase();
  const addressOf = cluster => cluster.address || cluster.serverKey;
  const detailOf = cluster => [cluster.env, addressOf(cluster), cluster.unavailable ? 'Недоступен' : ''].filter(Boolean).join(' · ');

  const people = new Map();
  const pending = () => [...draft.values()].flatMap(items => [...items.values()]);
  const button = (text, onclick, cls = 'btn') => el('button', { type: 'button', class: cls, onclick }, text);
  const meta = text => el('small', {}, text);
  const search = (label, oninput) => el('input', { type: 'search', placeholder: label, 'aria-label': label, oninput });
  const directory = el('div', { class: 'membership-directory' });
  const content = el('section', { class: 'membership-detail' });
  const status = el('p', { role: 'status' });
  const retry = button('Повторить загрузку', load);
  const element = el('div', { class: 'access-workspace' }, status, retry);
  let byCluster = false;
  let selected;
  let reviewing = false;

  function switchMode(value) {
    byCluster = value;
    selected = null;
    reviewing = false;
    lookup.value = '';
    renderDirectory();
    lookup.focus();
  }

  const lookup = search('Имя или логин', renderDirectory);
  const userMode = button([icon('users'), 'Пользователи'], () => switchMode(false));
  const clusterMode = button([icon('server'), 'Кластеры'], () => switchMode(true));
  const review = button('', () => {
    reviewing = !reviewing;
    renderDetail();
  });
  const list = el('div', { class: 'membership-list' });
  const side = el('aside', {}, el('div', { class: 'membership-modes' }, userMode, clusterMode), lookup, list, review);
  const back = button('К списку', () => {
    element.classList.remove('show-detail');
    (list.querySelector('[aria-pressed=true]') || lookup).focus();
  }, 'btn membership-back');
  const roleName = role => ({ Viewer: 'Просмотр', Operator: 'Оператор', Admin: 'Администратор' })[role] || role;
  const personName = user => user.displayName || user.account;
  const labelOf = (item, cluster) => cluster ? nameOf(item) : personName(item);
  const infoOf = (item, cluster) => cluster ? detailOf(item) : item.account;
  const includes = (item, query) => matches(query, item.displayName, item.account, item.name, item.alias,
    item.address, item.serverKey, item.env, item.id);

  function renderDirectory() {
    userMode.setAttribute('aria-pressed', String(!byCluster));
    clusterMode.setAttribute('aria-pressed', String(byCluster));
    lookup.placeholder = byCluster ? 'Кластер или адрес' : 'Имя или логин';
    lookup.setAttribute('aria-label', lookup.placeholder);
    const query = queryOf(lookup);
    const entries = (byCluster ? orderedClusters : [...people]).filter(([, item]) => includes(item, query));
    if (!entries.some(([key]) => key === selected)) selected = entries[0]?.[0];
    list.replaceChildren(...entries.map(([key, item]) => {
      const row = button([el('strong', {}, labelOf(item, byCluster)), meta(infoOf(item, byCluster))], () => {
        selected = key;
        reviewing = false;
        renderDetail();
        element.classList.add('show-detail');
        content.querySelector('input, h3')?.focus();
      }, 'membership-row');
      row.dataset.key = key;
      return row;
    }));
    if (!entries.length) list.append(meta('Ничего не найдено'));
    list.scrollTop = 0;
    renderDetail();
  }

  function updateDirectory() {
    const changes = pending();
    const edited = new Set(changes.map(c => byCluster ? clusterKey(c.serverKey, c.clusterId) : c.userSid.toLowerCase()));
    for (const row of list.querySelectorAll('button')) {
      row.setAttribute('aria-pressed', String(!reviewing && row.dataset.key === selected));
      row.classList.toggle('is-edited', edited.has(row.dataset.key));
    }
    review.textContent = reviewing ? 'К назначениям' : 'Изменения (' + changes.length + ')';
    review.disabled = !changes.length;
    review.setAttribute('aria-pressed', String(reviewing));
    if (reviewing) element.classList.add('show-detail');
  }

  function changeGrant(sid, key, enabled) {
    const items = draft.get(sid) || new Map();
    const user = people.get(sid);
    const cluster = options.get(key);
    if (enabled === !!baseline.get(sid)?.has(key)) items.delete(key);
    else items.set(key, { userSid: user.sid, serverKey: cluster.serverKey, clusterId: cluster.id,
      enabled, name: [personName(user), nameOf(cluster), cluster.serverKey].join(' · ') });
    if (items.size) draft.set(sid, items);
    else draft.delete(sid);
  }

  function renderDetail() {
    const changes = pending();
    if (!changes.length) reviewing = false;
    updateDirectory();
    content.replaceChildren(back);
    if (reviewing) {
      const items = el('div', { class: 'membership-list' });
      for (const c of changes) {
        const sid = c.userSid.toLowerCase();
        const key = clusterKey(c.serverKey, c.clusterId);
        const user = people.get(sid), cluster = options.get(key);
        items.append(el('div', { class: 'membership-change' },
          el('div', {}, el('strong', {}, personName(user), ' · ', user.account),
            meta([c.enabled ? 'Добавить' : 'Снять', roleName(baseline.get(sid)?.get(key)?.role || 'Operator'),
              nameOf(cluster), detailOf(cluster)].join(' · '))),
          button('Отменить', () => {
            const offset = items.scrollTop;
            changeGrant(sid, key, !c.enabled);
            onChange();
            renderDetail();
            const next = content.querySelector('.membership-list');
            if (next) next.scrollTop = offset;
            content.querySelector('h3')?.focus();
          })));
      }
      content.append(el('h3', { tabindex: '-1' }, 'Изменения до сохранения (' + changes.length + ')'), items);
      return;
    }
    if (!selected) {
      content.append(meta(byCluster ? 'Выберите кластер' : 'Выберите пользователя'));
      return;
    }
    const subject = (byCluster ? options : people).get(selected);
    const extra = !byCluster && baseGrants.get(selected);
    content.append(el('div', {}, el('h3', { tabindex: '-1' }, labelOf(subject, byCluster)),
      meta(infoOf(subject, byCluster) + (extra ? ' · Отдельных баз: ' + extra : ''))),
      meta('Новые назначения дают роль «Оператор». Права на отдельные базы и группы AD не меняются.'));
    const filter = search(byCluster ? 'Найти пользователя' : 'Найти кластер', renderLists);
    const env = el('select', { 'aria-label': 'Среда', onchange: renderLists },
      el('option', { value: '' }, 'Все среды'), environments.map(value => el('option', { value }, value)));
    const columns = el('div', { class: 'membership-columns' });
    const feedback = el('span', { role: 'status', class: 'membership-feedback' });
    content.append(el('div', { class: 'membership-filters' }, filter, !byCluster && environments.length ? env : null),
      columns, feedback);
    const pairs = (byCluster ? [...people] : orderedClusters).map(([id, item]) => {
      const [sid, key] = byCluster ? [id, selected] : [selected, id];
      return { item, sid, key, prior: baseline.get(sid)?.get(key) };
    });

    function renderLists() {
      feedback.textContent = '';
      const query = queryOf(filter);
      const groups = [[], []];
      for (const pair of pairs) {
        if (!includes(pair.item, query) || (env.value && pair.item.env !== env.value)) continue;
        const change = draft.get(pair.sid)?.get(pair.key);
        const assigned = change?.enabled ?? !!pair.prior;
        if (!assigned && !pair.prior && options.get(pair.key).unavailable) continue;
        groups[Number(assigned)].push({ ...pair, change });
      }
      columns.replaceChildren(...groups.map((group, index) => {
        const adding = !index;
        const title = byCluster ? (adding ? 'Доступные пользователи' : 'Участники') :
          (adding ? 'Доступные кластеры' : 'Членство в кластерах');
        const marked = new Set();
        const all = el('input', { type: 'checkbox', disabled: !group.length, 'aria-label': 'Выбрать все · ' + title });
        const action = button('', () => {
          for (const { sid, key } of marked) changeGrant(sid, key, adding);
          onChange();
          updateDirectory();
          renderLists();
          feedback.textContent = (adding ? 'Добавлено: ' : 'Снято: ') + marked.size + ' · Изменения не сохранены';
          const targets = columns.querySelectorAll('section');
          (targets[index].querySelector('input:enabled') || targets[1-index].querySelector('input:enabled') || filter).focus();
        }, adding ? 'btn btn-accent' : 'btn');
        function sync() {
          all.indeterminate = marked.size > 0 && marked.size < group.length;
          all.checked = !!marked.size && marked.size === group.length;
          action.disabled = !marked.size;
          action.textContent = (adding ? 'Добавить' : 'Удалить из списка') + (marked.size ? ' (' + marked.size + ')' : '');
        }
        const rows = el('div', { class: 'membership-list' });
        for (const pair of group) {
          const check = el('input', { type: 'checkbox', onchange: () => {
            if (check.checked) marked.add(pair);
            else marked.delete(pair);
            sync();
          } });
          const note = [infoOf(pair.item, !byCluster), pair.prior ? roleName(pair.prior.role) : '',
            pair.change ? (adding ? 'К удалению' : 'К добавлению') : ''].filter(Boolean).join(' · ');
          rows.append(el('label', { class: 'membership-option' + (pair.change ? ' is-edited' : '') }, check,
            el('span', {}, el('strong', {}, labelOf(pair.item, !byCluster)), meta(note))));
        }
        if (!group.length) rows.append(meta(query || env.value ? 'Нет совпадений' : adding ? 'Нет доступных записей' : 'Нет назначений'));
        all.onchange = () => {
          marked.clear();
          rows.querySelectorAll('input').forEach((box, i) => {
            box.checked = all.checked;
            if (all.checked) marked.add(group[i]);
          });
          sync();
        };
        sync();
        return el('section', {}, el('label', { class: 'membership-head' }, all, title, el('b', {}, group.length)), rows, action);
      }));
    }
    renderLists();
  }

  async function load() {
    retry.hidden = true;
    status.textContent = 'Загрузка пользователей…';
    try {
      const users = await api('GET', '/api/access-rules/users');
      users.sort((a, b) => compareNaturalRu(personName(a), personName(b)));
      for (const user of users) people.set(user.sid.toLowerCase(), user);
      if (!people.size) {
        status.textContent = 'В группе нет пользователей.';
        return;
      }
      element.replaceChildren(side, content);
      switchMode(false);
    } catch (error) {
      status.textContent = error.message || 'Не удалось получить пользователей из AD.';
      retry.hidden = false;
    }
  }

  return { element, load, pending, commit(changes) {
    for (const change of changes) {
      const sid = change.userSid.toLowerCase();
      const key = clusterKey(change.serverKey, change.clusterId);
      if (!baseline.has(sid)) baseline.set(sid, new Map());
      if (change.enabled) baseline.get(sid).set(key, { role: 'Operator' });
      else baseline.get(sid).delete(key);
    }
    draft.clear();
    renderDetail();
  } };
}


function showGlobalProblems() {
  setBreadcrumbs();
  const status = el('p', { class: 'operations-status scan-stats', role: 'status' });
  const progress = el('progress', { class: 'problems-progress', 'aria-label': 'Проверка кластеров', hidden: true });
  const retry = el('button', { type: 'button', class: 'btn', hidden: true, onclick: () => {
    if (!state.treeLoadedAt || state.tree.some(node => node.error)) {
      retry.disabled = true;
      loadTree().finally(() => { retry.disabled = false; });
    } else {
      runRefresh();
    }
  } }, 'Повторить опрос');
  const grid = new DataGrid({
    id: 'global-problems',
    rowKey: r => r.key,
    emptyIcon: 'warning',
    emptyTitle: 'Нет записей',
    columns: [
      { key: 'clusterName', title: 'Кластер', render: (r, name) => el('button', {
        type: 'button', class: 'table-nav-link', title: r.clusterAddress,
        onclick: () => select({ type: 'cluster', serverKey: r.serverKey, clusterId: r.clusterId, section: 'problems' })
      }, name) },
      { key: 'clusterAddress', title: 'Адрес кластера', hidden: true, render: (_, value) => el('span', { class: 'mono' }, value) },
      ...problemColumns(null),
    ],
  });
  const emptyTitle = el('strong');
  const emptyDetail = el('span');
  const empty = el('div', { class: 'problems-empty' },
    icon('warning'), emptyTitle, emptyDetail);
  const monitor = createMonitor(grid,empty);
  const panel = el('section', { class: 'card operations-page problems-page' },
    el('header', { class: 'operations-heading' },
      el('div', { class: 'problems-heading-text' }, el('h1', {}, 'Мониторинг'), status),
      retry, monitor.settings),
    progress, monitor.controls, empty, grid.element, monitor.view);
  setContent(panel);
  grid.element.hidden = true;
  emptyTitle.textContent = state.treeLoadFailed ? 'Не удалось получить список кластеров' : 'Получаем список кластеров…';
  retry.hidden = !state.treeLoadFailed;

  const baseNames = new Map();
  const rowsByCluster = new Map();
  let rows = [];
  let rowsDirty = false;
  state.refreshCurrent = async () => {
    if (!state.treeLoadedAt) {
      await loadTree();
      return;
    }
    const clusters = allClusters();
    const offline = state.tree.filter(node => node.error).length;
    const known = new Set(clusters.map(({ key }) => key));
    for (const key of rowsByCluster.keys()) {
      if (!known.has(key) && rowsByCluster.delete(key)) rowsDirty = true;
    }
    const controller = new AbortController();
    const observer = new MutationObserver(() => {
      if (!panel.isConnected) controller.abort();
    });
    observer.observe(panel.parentNode, { childList: true });
    const samples = new Map();
    const enrichment = [];
    let checked = 0;
    let partial = 0;
    let updateFrame = 0;
    const incomplete = [];

    function renderState(scanning) {
      progress.hidden = !scanning;
      progress.max = clusters.length || 1;
      progress.value = checked + partial;
      retry.hidden = scanning || !(partial || offline);
      const critical = rows.filter(r => r.severity === 'critical').length;
      const metric = (name, value, tone = '') => el('span', { class: 'scan-metric ' + tone }, name, el('strong', {}, String(value)));
      status.replaceChildren(
        metric('Проверено', checked + ' / ' + clusters.length),
        metric('Критические', critical, critical ? 'scan-critical' : ''),
        metric('Предупреждения', rows.length - critical, rows.length > critical ? 'scan-warn' : ''),
        metric('Неполные данные', partial, partial ? 'scan-warn' : ''),
        metric('RAS вне сети', offline, offline ? 'scan-critical' : ''));
      status.title = incomplete.join(', ');
      monitor.visibility(rows.length > 0);
      if (rows.length) return;
      emptyTitle.textContent = scanning ? 'Проверяем сеансы'
        : partial || offline ? 'Опрос завершён с неполными данными'
        : clusters.length ? 'Проблем не найдено' : 'Нет доступных кластеров';
      emptyDetail.textContent = scanning ? 'Найденные проблемы появятся по мере проверки.'
        : partial || offline ? 'Повторите опрос, когда кластеры будут доступны.' : '';
    }

    function renderRows() {
      if (!rowsDirty) return;
      rowsDirty = false;
      rows = Array.from(rowsByCluster.values()).flat().sort((a, b) => b.severityScore - a.severityScore);
      grid.setRows(rows);
    }

    function publishProgress() {
      if (updateFrame || controller.signal.aborted) return;
      updateFrame = setTimeout(() => {
        updateFrame = 0;
        if (!panel.isConnected) return;
        renderRows();
        renderState(checked + partial < clusters.length);
      }, 150);
    }

    renderRows();
    renderState(clusters.length > 0);
    try {
      await runLimited(clusters, 6, async ({ node, cluster, key }) => {
        if (controller.signal.aborted) return;
        const serverKey = node.server.key;
        const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(20000)]);
        const started = performance.now();
        const lookup = createLookup(serverKey, cluster.id, true, signal);
        let sessions = [];
        let complete = true;
        try {
          if (cluster.infobasesOnly) {
            for (const ib of await lookup.loadInfobases()) {
              if (signal.aborted) { complete = false; break; }
              try { for (const session of await lookup.loadSessions(ib.id)) sessions.push(session); }
              catch { complete = false; }
            }
          } else {
            sessions = await lookup.loadSessions();
          }
        } catch { complete = false; }
        if (controller.signal.aborted) return;
        if (complete) checked++;
        else {
          partial++;
          incomplete.push(cluster.alias || cluster.name || clusterAddress(cluster));
        }
        const ms = Math.round(performance.now()-started);
        const cached = baseNames.get(key);
        if (!cluster.infobasesOnly && cached?.expires > Date.now()) lookup.infobases = cached.items;
        const problems = analyzeSessionProblems(sessions, lookup);
        samples.set(key, {key,serverKey,clusterId:cluster.id,name:cluster.alias || cluster.name || clusterAddress(cluster),
          env:envOf(node),ms,complete,sessions,lookup,issues:new Map(problems.map(p=>[p.id,p]))});
        if (problems.length) {
          const address = clusterAddress(cluster);
          rowsByCluster.set(key, problems.map(problem => ({
            ...problem, key: key + '/' + problem.id, lookup, serverKey, clusterId: cluster.id,
            clusterName: cluster.alias || cluster.name || address, clusterAddress: address,
          })));
          rowsDirty = true;

        } else if (rowsByCluster.delete(key)) {
          rowsDirty = true;
        }
        if (!cluster.infobasesOnly && sessions.length) enrichment.push({ key, serverKey, clusterId: cluster.id, problems, lookup, sessions });
        publishProgress();
      });
      if (!panel.isConnected) return;
      renderRows();
      renderState(false);

      monitor.update(new Map(clusters.map(({key})=>[key,samples.get(key)])));
      let namesChanged = false;
      await runLimited(enrichment, 6, async ({ key, serverKey, clusterId, problems, lookup, sessions }) => {
        if (controller.signal.aborted) return;
        const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(8000)]);
        const metadata = createLookup(serverKey, clusterId, true, signal);
        metadata.infobases = lookup.infobases;
        metadata.processes = lookup.processes;
        const requests = [];
        if (sessions.some(row => row.infobaseId && !lookup.infobaseName(row.infobaseId))) requests.push(metadata.loadInfobases());
        if (problems.some(row => !row.appServerHost && row.processId)) requests.push(metadata.loadProcesses());
        if (!requests.length) return;
        await Promise.allSettled(requests);
        if (!panel.isConnected || (lookup.infobases === metadata.infobases && lookup.processes === metadata.processes)) return;
        if (metadata.infobases !== lookup.infobases) {
          baseNames.set(key, {items:metadata.infobases, expires:Date.now()+120000});
          namesChanged = true;
        }
        lookup.infobases = metadata.infobases;
        lookup.processes = metadata.processes;
        if (!problems.length) return;
        rowsDirty = true;
        publishProgress();
      });
      if (panel.isConnected) {
        renderRows();
        if (namesChanged) monitor.refreshNames();
      }
    } finally {
      clearTimeout(updateFrame);
      observer.disconnect();
    }
  };
  if (state.treeLoadedAt) runRefresh();
}

async function init() {
  loadAbout();

  try {
    state.me = await api('GET', '/api/me');
  } catch {
    state.me = { isAuthenticated: false, role: 'None' };
  }

  setupUserBadge();

  if (!state.me?.isAuthenticated || state.me?.role === 'None') {
    setStatus('idle', 'Ожидание входа');
    showLoginModal();
    return;
  }

  await continueInitAfterAuth();
}

let appStarted = false;
async function continueInitAfterAuth() {
  if (appStarted) {
    state.keys = null;
    state.repositories = null;
    state.services.clear();
    state.infobases.clear();
    state.infobaseErrors.clear();
    if (canOpenView('keys')) loadKeys();
    if (canOpenView('repositories')) loadRepositories();
    await loadTree();
    return;
  }
  appStarted = true;

  if (state.view === 'registry' && !state.me.isSuperAdmin) {
    state.view = 'clusters';
    history.replaceState(null, '', selectionToHash(state.selected, state.view));
  }

  if (!can('Viewer')) {
    setContent(el('div', { class: 'error-state' },
      `У пользователя ${state.me.name} нет доступа к консоли. Нужна группа onesclusterconsole_admin или группа из правил секции Access файла appsettings.json.`));
    return;
  }

  applyZoom();
  applyTableScale();
  applyTableDensity();

  if (ZOOM_SUPPORTED) {
    $('#uiZoom').value = String(storage.get('ui:zoom', 'auto'));
    $('#uiZoom').addEventListener('change', () => { storage.set('ui:zoom', $('#uiZoom').value); applyZoom(); });
    window.addEventListener('resize', () => { if (storage.get('ui:zoom', 'auto') === 'auto') applyZoom(); });
  } else {
    $('#uiZoom').closest('label').classList.add('hidden');
  }

  const tableScaleBox = $('#uiTableScale');
  if (tableScaleBox) {
    tableScaleBox.value = String(storage.get('ui:tableScale', '1'));
    tableScaleBox.addEventListener('change', () => {
      storage.set('ui:tableScale', tableScaleBox.value);
      applyTableScale();
    });
  }

  const tableDensityBox = $('#uiTableDensity');
  if (tableDensityBox) {
    tableDensityBox.value = String(storage.get('ui:tableDensity', 'normal'));
    tableDensityBox.addEventListener('change', () => {
      storage.set('ui:tableDensity', tableDensityBox.value);
      applyTableDensity();
    });
  }

  $('#content').addEventListener('click', e => {
    const toggle = e.target.closest('.props-toggle');
    if (toggle) {
      e.stopPropagation();
      toggleCardCollapse();
      return;
    }
    const title = e.target.closest('.card-title, .object-title-row');
    if (!title || e.target.closest('button, a, input, select') || !title.closest('.card')?.querySelector('.props, .prop-groups, .object-stats')) return;
    toggleCardCollapse();
  });
  $('#navFilter').addEventListener('input', renderNav);
  $('#btnNavToggle').addEventListener('click', () => {
    const collapsed = document.body.classList.toggle('nav-collapsed');
    storage.set('nav:collapsed', collapsed);
  });
  document.body.classList.toggle('nav-collapsed', storage.get('nav:collapsed', false) === true);
  initNavResizer();
  const applyMetrics = () => {
    const collapsed = storage.get('metrics:collapsed', true) !== false;
    document.body.classList.toggle('metrics-collapsed', collapsed);
    $('#btnMetrics').classList.toggle('active', !collapsed);
    $('#btnMetrics').setAttribute('aria-expanded', String(!collapsed));
    $('#btnMetrics').title = collapsed ? 'Показать сводку: серверы, кластеры, базы, ключи, обнаружение' : 'Скрыть сводку';
  };
  $('#btnMetrics').addEventListener('click', () => {
    storage.set('metrics:collapsed', !document.body.classList.contains('metrics-collapsed'));
    applyMetrics();
  });
  applyMetrics();

  $('#btnAccessRules')?.addEventListener('click', openAccessRulesModal);

  const toggleOfflineBtn = $('#btnToggleOffline');
  if (toggleOfflineBtn) {
    const applyToggleOffline = () => {
      toggleOfflineBtn.classList.toggle('active', !!state.hideOffline);
      toggleOfflineBtn.setAttribute('aria-pressed', state.hideOffline ? 'true' : 'false');
      toggleOfflineBtn.title = state.hideOffline ? 'Показать все серверы (включая Offline)' : 'Скрыть недоступные (Offline) серверы';
    };
    applyToggleOffline();
    toggleOfflineBtn.addEventListener('click', () => {
      state.hideOffline = !state.hideOffline;
      storage.set('nav:hideOffline', state.hideOffline);
      applyToggleOffline();
      renderNav();
    });
  }

  applyTheme(document.documentElement.dataset.theme === 'dark' ? 'dark' : 'light');
  $('#btnTheme').addEventListener('click', () => applyTheme(document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark'));
  $('#btnSearch').addEventListener('click', openPalette);
  $('#btnRefresh').addEventListener('click', runRefresh);
  const settings = $('#settingsDialog');
  $('#btnSettings').addEventListener('click', () => settings.showModal());
  const profile = $('#accountDisclosure');
  document.addEventListener('click', e => {
    if (!profile.contains(e.target)) profile.open = false;
  });
  profile.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || !profile.open) return;
    e.stopPropagation();
    profile.open = false;
    $('#accountTrigger').focus();
  });
  setInterval(updateRefreshAge, 5000);
  document.querySelectorAll('.view-tab-btn').forEach(button => button.addEventListener('click', () => openView(button.dataset.view)));
  // Адрес страницы важнее запомненного выбора: если хэша/пути нет — открываем домашний экран (список баз/кластеров)
  const initialRoutePath = getRoutePath();
  const initialRoute = initialRoutePath ? hashToRoute(initialRoutePath) : null;
  if (initialRoute) {
    applyRoute(initialRoute);
  } else {
    state.selected = null;
    storage.remove('tree:selected');
  }
  if (!HOME_VIEWS.includes(state.view)) state.view = 'clusters';
  $('#autoRefresh').value = String(storage.get('autoRefreshV2', 30));
  $('#autoRefresh').addEventListener('change', scheduleAutoRefresh);
  scheduleAutoRefresh();

  loadDiscovery();
  if (canOpenView('keys')) loadKeys();
  if (canOpenView('repositories')) loadRepositories();
  setInterval(() => {
    if (!document.hidden && state.view === 'repositories' && !state.selected && !document.querySelector('.modal-backdrop, dialog[open]')) {
      loadRepositories();
    }
  }, 60_000);
  await loadTree();
}

init();
