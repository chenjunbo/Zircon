// Minimal bilingual text table. Elements with data-i18n="key" get their text replaced;
// data-i18n-placeholder sets placeholders. Missing keys fall back to English, then to the key.
(function () {
  const STRINGS = {
    zh: {
      'app.title': 'Zircon 管理后台',
      'login.subtitle': '请使用管理员账号登录',
      'login.tab.account': '管理员账号',
      'login.tab.master': '主密码',
      'login.email': '邮箱',
      'login.password': '密码',
      'login.masterPassword': '主密码',
      'login.masterHint': '主密码是 Server.ini 中 [System] MasterPassword 的值，仅用于首次部署时设置管理员。',
      'login.submit': '登录',
      'login.submitting': '正在登录…',
      'login.expired': '登录已过期，请重新登录。',
      'login.loggedOut': '已退出登录。',
      'error.invalid_credentials': '登录名或密码错误。',
      'error.locked_out': '失败次数过多，请在 {s} 秒后再试。',
      'error.master_disabled': '主密码登录未启用：请在 Server.ini 中把 [System] MasterPassword 改为至少 8 位的私有密码（不能是默认值）。',
      'error.server_stopped': '游戏服务器未运行，账号登录不可用，请使用主密码登录。',
      'error.network': '无法连接到服务器。',
      'error.generic': '请求失败（{code}）。',
      'lang.switch': 'English',
      'nav.overview': '概览',
      'nav.dashboard': '仪表盘',
      'nav.operations': '运营',
      'nav.players': '在线玩家',
      'nav.accounts': '账号',
      'nav.characters': '角色',
      'nav.logs': '日志',
      'nav.userdata': '用户数据',
      'nav.content': '游戏数据',
      'nav.items': '物品',
      'nav.monsters': '怪物',
      'nav.maps': '地图',
      'nav.npcs': 'NPC 与任务',
      'nav.magics': '技能与成长',
      'nav.economy': '经济与玩法',
      'nav.system': '系统',
      'nav.config': '服务器配置',
      'nav.diagnostics': '诊断',
      'nav.todo': '待做',
      'top.logout': '退出',
      'top.roleMaster': '主密码',
      'status.running': '运行中',
      'status.stopped': '已停止',
      'status.busy': '主循环繁忙',
      'status.offline': '无法连接',
      'dash.title': '仪表盘',
      'dash.environment': '服务器状态',
      'dash.players': '在线玩家',
      'dash.version': '服务端版本',
      'dash.session': '当前登录',
      'dash.role': '身份',
      'dash.account': '账号',
      'dash.expires': '登录有效期至',
      'dash.updated': '每 5 秒自动刷新',
      'todo.title': '尚未实现',
      'todo.body': '这个页面会在路线图任务 {task} 中完成，见 docs/ROADMAP_zh.md。',
    },
    en: {
      'app.title': 'Zircon Admin',
      'login.subtitle': 'Sign in with an administrator account',
      'login.tab.account': 'Admin account',
      'login.tab.master': 'Master password',
      'login.email': 'E-mail',
      'login.password': 'Password',
      'login.masterPassword': 'Master password',
      'login.masterHint': 'The master password is [System] MasterPassword in Server.ini. Use it only to set up the first administrator.',
      'login.submit': 'Sign in',
      'login.submitting': 'Signing in…',
      'login.expired': 'Your session expired. Please sign in again.',
      'login.loggedOut': 'You have signed out.',
      'error.invalid_credentials': 'Login name or password is incorrect.',
      'error.locked_out': 'Too many failed attempts. Try again in {s} seconds.',
      'error.master_disabled': 'Master password sign-in is disabled: set [System] MasterPassword in Server.ini to a private value of at least 8 characters (not the default).',
      'error.server_stopped': 'The game server is not running, so account sign-in is unavailable. Use the master password.',
      'error.network': 'Cannot reach the server.',
      'error.generic': 'Request failed ({code}).',
      'lang.switch': '中文',
      'nav.overview': 'Overview',
      'nav.dashboard': 'Dashboard',
      'nav.operations': 'Operations',
      'nav.players': 'Online players',
      'nav.accounts': 'Accounts',
      'nav.characters': 'Characters',
      'nav.logs': 'Logs',
      'nav.userdata': 'User data',
      'nav.content': 'Game data',
      'nav.items': 'Items',
      'nav.monsters': 'Monsters',
      'nav.maps': 'Maps',
      'nav.npcs': 'NPCs & quests',
      'nav.magics': 'Magic & progression',
      'nav.economy': 'Economy & activities',
      'nav.system': 'System',
      'nav.config': 'Server config',
      'nav.diagnostics': 'Diagnostics',
      'nav.todo': 'to do',
      'top.logout': 'Sign out',
      'top.roleMaster': 'master password',
      'status.running': 'Running',
      'status.stopped': 'Stopped',
      'status.busy': 'Game loop busy',
      'status.offline': 'Unreachable',
      'dash.title': 'Dashboard',
      'dash.environment': 'Server',
      'dash.players': 'Online players',
      'dash.version': 'Server version',
      'dash.session': 'Current session',
      'dash.role': 'Role',
      'dash.account': 'Account',
      'dash.expires': 'Session valid until',
      'dash.updated': 'Refreshes every 5 seconds',
      'todo.title': 'Not built yet',
      'todo.body': 'This page arrives with roadmap task {task} (see docs/ROADMAP_zh.md).',
    },
  };

  function current() {
    const saved = localStorage.getItem('zircon.lang');
    if (saved === 'zh' || saved === 'en') return saved;
    return (navigator.language || '').toLowerCase().startsWith('zh') ? 'zh' : 'en';
  }

  function t(key, values) {
    const lang = current();
    let text = (STRINGS[lang] && STRINGS[lang][key]) || STRINGS.en[key] || key;
    if (values) for (const name in values) text = text.replace('{' + name + '}', values[name]);
    return text;
  }

  function apply(root) {
    (root || document).querySelectorAll('[data-i18n]').forEach(el => { el.textContent = t(el.dataset.i18n); });
    (root || document).querySelectorAll('[data-i18n-placeholder]').forEach(el => { el.placeholder = t(el.dataset.i18nPlaceholder); });
    document.documentElement.lang = current() === 'zh' ? 'zh-CN' : 'en';
  }

  function toggle() {
    localStorage.setItem('zircon.lang', current() === 'zh' ? 'en' : 'zh');
    apply();
    document.dispatchEvent(new CustomEvent('languagechange'));
  }

  window.I18n = { t, apply, toggle, current };
})();
