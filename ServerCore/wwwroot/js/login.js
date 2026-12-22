(function () {
  const notice = document.getElementById('notice');
  const tabs = { account: document.getElementById('tab-account'), master: document.getElementById('tab-master') };
  const forms = { account: document.getElementById('form-account'), master: document.getElementById('form-master') };

  function show(kind, text) {
    notice.className = 'notice ' + (kind === 'error' ? 'notice-error' : 'notice-info');
    notice.textContent = text;
  }
  function hide() { notice.className = 'notice hidden'; notice.textContent = ''; }

  function select(name) {
    for (const key in tabs) {
      const on = key === name;
      tabs[key].setAttribute('aria-selected', on ? 'true' : 'false');
      forms[key].classList.toggle('hidden', !on);
    }
    hide();
    (name === 'account' ? document.getElementById('email') : document.getElementById('master')).focus();
  }

  async function submit(form, path, body) {
    const button = form.querySelector('button[type=submit]');
    button.disabled = true;
    button.textContent = I18n.t('login.submitting');
    hide();
    try {
      const session = await Api.post(path, body, { anonymous: true });
      Api.save(session);
      location.replace('app.html');
    } catch (err) {
      show('error', Api.errorText(err));
    } finally {
      button.disabled = false;
      button.textContent = I18n.t('login.submit');
    }
  }

  async function showServerStatus() {
    const dot = document.querySelector('#server-status .status-dot');
    const text = document.querySelector('#server-status .status-text');
    try {
      const health = await Api.get('api/health', { anonymous: true });
      dot.className = 'status-dot ' + (health.environment === 'running' ? 'ok' : 'warn');
      text.textContent = I18n.t(health.environment === 'running' ? 'status.running' : 'status.stopped');
    } catch {
      dot.className = 'status-dot bad';
      text.textContent = I18n.t('status.offline');
    }
  }

  tabs.account.addEventListener('click', () => select('account'));
  tabs.master.addEventListener('click', () => select('master'));
  forms.account.addEventListener('submit', e => {
    e.preventDefault();
    submit(forms.account, 'api/auth/login', { email: document.getElementById('email').value.trim(), password: document.getElementById('password').value });
  });
  forms.master.addEventListener('submit', e => {
    e.preventDefault();
    submit(forms.master, 'api/auth/master', { password: document.getElementById('master').value });
  });
  document.getElementById('lang').addEventListener('click', () => { I18n.toggle(); showServerStatus(); });

  I18n.apply();
  const existing = Api.session();
  if (existing && new Date(existing.expiresAt).getTime() > Date.now()) { location.replace('app.html'); return; }
  Api.clear();

  const reason = new URLSearchParams(location.search).get('reason');
  if (reason === 'expired') show('info', I18n.t('login.expired'));
  if (reason === 'loggedout') show('info', I18n.t('login.loggedOut'));
  showServerStatus();
  document.getElementById('email').focus();
})();
