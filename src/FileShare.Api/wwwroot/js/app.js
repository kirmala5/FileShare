// Общие функции Web-интерфейса: хранение JWT, обёртка над fetch, навигация, форматирование.
(function () {
  const Auth = {
    get token() {
      const exp = localStorage.getItem('expiresAt');
      if (exp && new Date(exp) <= new Date()) { Auth.clear(); return null; }
      return localStorage.getItem('token');
    },
    get username() { return localStorage.getItem('username'); },
    get role() { return localStorage.getItem('role'); },
    set(d) {
      localStorage.setItem('token', d.token);
      localStorage.setItem('expiresAt', d.expiresAt);
      localStorage.setItem('username', d.username);
      localStorage.setItem('role', d.role);
    },
    clear() { ['token', 'expiresAt', 'username', 'role'].forEach(k => localStorage.removeItem(k)); }
  };
  window.Auth = Auth;

  window.esc = s => String(s ?? '').replace(/[&<>"']/g,
    c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  window.fmtSize = b => {
    if (b < 1024) return b + ' Б';
    const u = ['КБ', 'МБ', 'ГБ', 'ТБ']; let i = -1;
    do { b /= 1024; i++; } while (b >= 1024 && i < u.length - 1);
    return b.toFixed(b >= 10 ? 0 : 1) + ' ' + u[i];
  };
  window.fmtDate = d => d ? new Date(d).toLocaleString('ru-RU') : '—';

  window.showMsg = (text, ok) => {
    const el = document.getElementById('msg');
    if (!el) return;
    el.textContent = text || '';
    el.className = 'msg ' + (text ? (ok ? 'ok' : 'error') : '');
  };

  async function errorMessage(res) {
    try {
      const j = await res.clone().json();
      if (j.errors) return Object.values(j.errors).flat()[0];
      return j.detail || j.title || ('Ошибка ' + res.status);
    } catch { return res.status === 429 ? 'Слишком много запросов, попробуйте позже.' : ('Ошибка ' + res.status); }
  }
  window.errorMessage = errorMessage;

  window.api = async (path, opts = {}) => {
    const headers = Object.assign({}, opts.headers);
    if (Auth.token) headers['Authorization'] = 'Bearer ' + Auth.token;
    const init = { method: opts.method || 'GET', headers };
    if (opts.json !== undefined) { headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(opts.json); }
    const res = await fetch(path, init);
    if (res.status === 401) { Auth.clear(); location.href = '/login'; throw new Error('Требуется вход'); }
    if (!res.ok) throw new Error(await errorMessage(res));
    if (res.status === 204) return null;
    return (res.headers.get('content-type') || '').includes('json') ? res.json() : res;
  };

  window.requireAuth = () => { if (!Auth.token) { location.href = '/login'; return false; } return true; };

  // Скачивание с JWT: fetch -> blob -> временная ссылка
  window.downloadAuth = async (url, filename) => {
    const res = await fetch(url, { headers: { Authorization: 'Bearer ' + Auth.token } });
    if (!res.ok) throw new Error(await errorMessage(res));
    const blob = await res.blob();
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob); a.download = filename;
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 10000);
  };

  function renderNav() {
    const nav = document.getElementById('nav');
    if (!nav) return;
    if (Auth.token) {
      nav.innerHTML = '<a href="/files">Файлы</a><a href="/files/upload">Загрузка</a>' +
        (Auth.role === 'Admin' ? '<a href="/admin">Админ</a>' : '') +
        '<span style="color:#aab;margin-left:16px">' + esc(Auth.username) + '</span>' +
        '<a href="#" id="logout">Выйти</a>';
      document.getElementById('logout').onclick = e => { e.preventDefault(); Auth.clear(); location.href = '/login'; };
    } else {
      nav.innerHTML = '<a href="/login">Вход</a><a href="/register">Регистрация</a>';
    }
  }
  document.addEventListener('DOMContentLoaded', renderNav);
})();
