// Fetch wrapper for the admin API. The session token lives in sessionStorage (cleared when the tab closes).
(function () {
  const KEY = 'zircon.session';
  let refreshTimer = null;

  function session() {
    try { return JSON.parse(sessionStorage.getItem(KEY)); } catch { return null; }
  }

  function save(s) {
    sessionStorage.setItem(KEY, JSON.stringify(s));
    scheduleRefresh();
  }

  function clear() {
    sessionStorage.removeItem(KEY);
    if (refreshTimer) clearTimeout(refreshTimer);
    refreshTimer = null;
  }

  // Error with the server's error code (e.g. invalid_credentials) and HTTP status.
  class ApiError extends Error {
    constructor(status, body) {
      super((body && body.message) || ('HTTP ' + status));
      this.status = status;
      this.code = body && body.error;
      this.body = body;
    }
  }

  async function request(method, path, body, options) {
    options = options || {};
    const headers = { 'Accept': 'application/json' };
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    const s = session();
    if (s && !options.anonymous) headers['Authorization'] = 'Bearer ' + s.token;

    let response;
    try {
      response = await fetch(path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), cache: 'no-store' });
    } catch (e) {
      throw new ApiError(0, { error: 'network' });
    }

    let data = null;
    const text = await response.text();
    if (text) { try { data = JSON.parse(text); } catch { data = null; } }

    if (response.status === 401 && s && !options.anonymous) {
      clear();
      location.replace('index.html?reason=expired');
      throw new ApiError(401, data);
    }
    if (!response.ok) throw new ApiError(response.status, data);
    return data;
  }

  // Refresh at 80% of the remaining lifetime so an open tab stays signed in.
  function scheduleRefresh() {
    if (refreshTimer) clearTimeout(refreshTimer);
    const s = session();
    if (!s) return;
    const left = new Date(s.expiresAt).getTime() - Date.now();
    if (left <= 0) return;
    refreshTimer = setTimeout(async () => {
      try { save(await request('POST', 'api/auth/refresh')); } catch { /* 401 handler redirects */ }
    }, Math.max(1000, left * 0.8));
  }

  async function logout() {
    try { await request('POST', 'api/auth/logout'); } catch { /* already gone */ }
    clear();
    location.replace('index.html?reason=loggedout');
  }

  function errorText(err) {
    if (!(err instanceof ApiError)) return I18n.t('error.network');
    if (err.code === 'locked_out') return I18n.t('error.locked_out', { s: err.body.retryAfterSeconds });
    const msg = I18n.msg ? I18n.msg((err.body && err.body.message) || '') : ((err.body && err.body.message) || '');
    if (err.code === 'invalid') return I18n.t('error.invalid', { msg });
    if (err.code && I18n.t('error.' + err.code) !== 'error.' + err.code) return I18n.t('error.' + err.code, { msg });
    return I18n.t('error.generic', { code: err.status });
  }

  // Decision 17: a file as the raw request body (no form parsing on the server).
  async function upload(path, file) {
    const s = session();
    const headers = { 'Accept': 'application/json', 'Content-Type': 'application/octet-stream' };
    if (s) headers['Authorization'] = 'Bearer ' + s.token;
    let response;
    try { response = await fetch(path, { method: 'PUT', headers, body: file, cache: 'no-store' }); }
    catch (e) { throw new ApiError(0, { error: 'network' }); }
    const text = await response.text();
    let data = null;
    if (text) { try { data = JSON.parse(text); } catch { data = null; } }
    if (response.status === 401 && s) { clear(); location.replace('index.html?reason=expired'); }
    if (!response.ok) throw new ApiError(response.status, data);
    return data;
  }

  // A binary answer (an image) as a Blob; errors as for request().
  async function blob(path) {
    const s = session();
    const headers = {};
    if (s) headers['Authorization'] = 'Bearer ' + s.token;
    let response;
    try { response = await fetch(path, { headers, cache: 'no-store' }); }
    catch (e) { throw new ApiError(0, { error: 'network' }); }
    if (response.status === 401 && s) { clear(); location.replace('index.html?reason=expired'); }
    if (!response.ok) {
      let data = null;
      try { data = JSON.parse(await response.text()); } catch { data = null; }
      throw new ApiError(response.status, data);
    }
    return response.blob();
  }

  window.Api = {
    blob,
    upload,
    session, save, clear, logout, errorText, scheduleRefresh, ApiError,
    get: (path, options) => request('GET', path, undefined, options),
    post: (path, body, options) => request('POST', path, body, options),
    put: (path, body, options) => request('PUT', path, body, options),
    del: (path, options) => request('DELETE', path, undefined, options),
  };
})();
