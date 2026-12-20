(() => {
  'use strict';

  const t = (fa, en) => MR.t(fa, en);
  const s = key => MR.s(key);
  const $ = (sel, root = document) => root.querySelector(sel);
  const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));
  const esc = value => String(value ?? '').replace(/[&<>"']/g,
    ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch]));

  class ApiError extends Error {
    constructor(data, status) {
      super((data && (data.error || data.message)) || ('HTTP ' + status));
      this.data = data || {};
      this.status = status;
    }
  }

  let session = { authenticated: false, hasPassword: false, firstRun: true, version: '', port: 0 };
  let license = {
    required: false, valid: false, state: '', edition: 'community',
    machineId: '', eulaAccepted: true, customer: '', expiresAt: null
  };
  let licenseMode = 'online';
  let state = { providers: [], models: [], keys: [], settings: {} };
  let overview = {};
  let presets = [];
  let projects = [];
  let skills = [];
  let currentPage = 'chat';
  let chat = {
    conversations: [],
    activeId: '',
    messages: [],
    models: [],
    model: '',
    projectId: '',
    skillIds: [],
    effort: '',
    attachments: [],
    busy: false,
    controller: null
  };
  let cowork = {
    runs: [],
    models: [],
    activeId: '',
    detail: null,
    changes: [],
    filter: '',
    fresh: false,
    recentWorkspaces: [],
    terminal: { workspace: '', output: '', git: '' },
    timer: null
  };
  let computer = {
    runs: [],
    models: [],
    activeId: '',
    detail: null,
    timer: null,
    shotTimer: null,
    resolved: new Set()
  };

  async function api(path, options = {}) {
    const init = {
      method: options.method || 'GET',
      credentials: 'same-origin',
      headers: { 'X-MinuAI': '1' }
    };
    if (options.body !== undefined) {
      init.headers['Content-Type'] = 'application/json';
      init.body = JSON.stringify(options.body);
    }
    const response = await fetch(path, init);
    const text = await response.text();
    let data = null;
    if (text) {
      try { data = JSON.parse(text); } catch { data = { raw: text }; }
    }
    if (response.status === 401 && !options.allowUnauthorized) {
      showAuth();
      throw new ApiError({ error: 'unauthorized' }, 401);
    }
    if (response.status === 402) {
      try { await loadLicense(); } catch { }
      showLicense();
      throw new ApiError({ error: 'license_required' }, 402);
    }
    if (!response.ok) throw new ApiError(data, response.status);
    return data;
  }

  const errorText = err => {
    const code = (err && err.data && err.data.error) || err.message || 'error';
    const map = {
      invalid_password: t('رمز عبور نادرست است.', 'Wrong password.'),
      password_too_short: t('رمز عبور باید حداقل ۸ نویسه باشد.', 'Password must be at least 8 characters.'),
      too_many_attempts: t('کمی صبر کنید و دوباره تلاش کنید.', 'Please wait a moment and try again.'),
      unauthorized: t('نشست منقضی شده است؛ دوباره وارد شوید.', 'Session expired; sign in again.'),
      not_found: t('مورد پیدا نشد.', 'Not found.'),
      invalid_base_url: t('آدرس Base URL معتبر نیست.', 'Base URL is not valid.'),
      provider_name_required: s('providerNameRequired'),
      model_id_required: s('modelIdRequired'),
      account_key_required: s('accountKeyRequired'),
      no_account: t('این ارائه‌دهنده حساب فعالی ندارد.', 'This provider has no usable account.'),
      key_unavailable: t('متن این کلید ذخیره نشده است.', 'The full value of this key was not stored.'),
      invalid_api_key: t('کلید API نامعتبر است.', 'Invalid API key.'),
      free_scope: t('این کلید فقط به مدل‌های رایگان دسترسی دارد.', 'This key only reaches free models.'),
      model_not_found: t('مدل پیدا نشد.', 'Model not found.'),
      upstream_auth: t('کلید ارائه‌دهنده رد شد.', 'The provider rejected the key.'),
      rate_limited: t('محدودیت مصرف؛ حساب دیگری امتحان می‌شود.', 'Rate limited; another account will be tried.'),
      upstream_timeout: t('پاسخ ارائه‌دهنده دیر شد.', 'The provider timed out.'),
      upstream_unreachable: t('ارتباط با ارائه‌دهنده برقرار نشد.', 'The provider could not be reached.'),
      upstream_error: t('ارائه‌دهنده خطای سرور داد.', 'The provider returned a server error.'),
      upstream_rejected: t('درخواست توسط ارائه‌دهنده رد شد.', 'The provider rejected the request.'),
      no_route: t('هیچ ارائه‌دهنده‌ای این درخواست را نپذیرفت.', 'No provider could serve this request.'),
      goal_required: s('coworkGoalRequired'),
      model_required: s('coworkNoModel'),
      workspace_required: s('coworkWorkspaceRequired'),
      workspace_not_absolute: t('مسیر پوشهٔ کار باید کامل باشد.', 'The workspace path must be absolute.'),
      workspace_missing: t('پوشهٔ کار پیدا نشد.', 'The workspace folder does not exist.'),
      workspace_invalid: t('مسیر پوشهٔ کار معتبر نیست.', 'The workspace path is not valid.'),
      run_not_found: t('وظیفه پیدا نشد.', 'Job not found.'),
      run_is_running: t('این وظیفه در حال اجراست.', 'This job is still running.'),
      action_required: t('اقدام مشخص نشده است.', 'No action was specified.')
      ,
      license_required: s('licenseText'),
      license_missing: t('کلید لایسنس را وارد کنید.', 'Enter a license key.'),
      license_malformed: t('کلید لایسنس معتبر نیست.', 'The license key is not valid.'),
      license_bad_signature: t('امضای لایسنس معتبر نیست.', 'The license signature is not valid.'),
      license_version: t('نسخهٔ لایسنس پشتیبانی نمی‌شود.', 'This license version is not supported.'),
      license_wrong_edition: t('این لایسنس برای نسخه تجاری صادر نشده است.', 'This license is not for the commercial edition.'),
      license_wrong_machine: t('این لایسنس برای دستگاه دیگری صادر شده است.', 'This license was issued for a different machine.'),
      license_expired: t('این لایسنس منقضی شده است.', 'This license has expired.'),
      license_invalid: t('لایسنس معتبر نیست.', 'The license is not valid.')
      ,
      license_revoked: s('licenseRevoked'),
      license_not_found: s('licenseNotFound'),
      license_expired: t('این لایسنس منقضی شده است.', 'This license has expired.'),
      seat_limit: s('seatLimit'),
      server_unreachable: s('serverUnreachable'),
      invalid_server_url: s('invalidServerUrl'),
      signing_key_missing: t('سرور کلید امضا ندارد.', 'The server has no signing key.')
    };
    return map[code] || String(code);
  };

  // ---------- theme ----------
  const media = window.matchMedia('(prefers-color-scheme: dark)');
  const resolveTheme = choice =>
    choice === 'system' ? (media.matches ? 'dark' : 'light') : (choice === 'light' ? 'light' : 'dark');

  function applyTheme(choice) {
    const theme = resolveTheme(choice);
    document.documentElement.dataset.theme = theme;
    localStorage.setItem('minuai.theme', choice);
    const button = $('#themeBtn');
    if (button) button.textContent = theme === 'dark' ? '☾' : '☀';
  }
  media.addEventListener('change', () => {
    if ((localStorage.getItem('minuai.theme') || 'system') === 'system') applyTheme('system');
  });

  // ---------- ui helpers ----------
  let toastTimer = null;
  function toast(message, bad = false) {
    const el = $('#toast');
    el.textContent = message;
    el.classList.toggle('bad', bad);
    el.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { el.hidden = true; }, 3200);
  }

  async function copy(text) {
    const value = String(text ?? '');
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        await navigator.clipboard.writeText(value);
        toast(s('copied'));
        return;
      }
    } catch {
      // fall back to the selection-based copy below
    }
    try {
      const area = document.createElement('textarea');
      area.value = value;
      area.setAttribute('readonly', '');
      area.style.position = 'fixed';
      area.style.insetBlockStart = '-1000px';
      document.body.appendChild(area);
      area.select();
      const ok = document.execCommand('copy');
      area.remove();
      if (ok) {
        toast(s('copied'));
        return;
      }
    } catch {
      // reported below
    }
    toast(t('کپی نشد', 'Copy failed'), true);
  }

  function openModal(title, html, onMount) {
    $('#modalTitle').textContent = title;
    $('#modalBody').innerHTML = html;
    $('#modal').hidden = false;
    if (onMount) onMount($('#modalBody'));
  }
  function closeModal() {
    $('#modal').hidden = true;
    $('#modalBody').innerHTML = '';
  }

  // ---------- commands (slash + palette) ----------
  function commandList() {
    return [
      { id: 'new', label: s('cmdNew'), run: () => $('#chatNew')?.click() },
      { id: 'model', label: s('cmdModelAuto'), run: () => setAutoModel() },
      { id: 'theme', label: s('cmdTheme'), run: () => cycleTheme() },
      { id: 'stop', label: s('stop'), run: () => $('#chatStop')?.click() },
      { id: 'export', label: s('cmdExport'), run: () => exportChat('md') },
      { id: 'chat', label: s('chat'), run: () => { location.hash = '#/chat'; } },
      { id: 'cowork', label: s('cowork'), run: () => { location.hash = '#/cowork'; } },
      { id: 'computer', label: s('computer'), run: () => { location.hash = '#/computer'; } },
      { id: 'tools', label: s('tools'), run: () => { location.hash = '#/tools'; } },
      { id: 'search', label: s('search'), run: () => { location.hash = '#/search'; } },
      { id: 'settings', label: s('settings'), run: () => { location.hash = '#/settings'; } }
    ];
  }

  function runCommand(id) {
    const command = commandList().find(item => item.id === id);
    if (!command) return false;
    command.run();
    return true;
  }

  async function cycleTheme() {
    const order = ['system', 'light', 'dark'];
    const current = state.settings?.theme || 'system';
    const next = order[(order.indexOf(current) + 1) % order.length];
    try {
      await api('/admin/api/settings', { method: 'POST', body: { theme: next } });
      if (state.settings) state.settings.theme = next;
      applyTheme(next);
      toast(s('theme') + ': ' + next);
    } catch (err) { toast(errorText(err), true); }
  }

  function setAutoModel() {
    chat.model = 'auto';
    const select = $('#chatModel');
    if (select) select.value = 'auto';
    toast(s('modelAuto'));
  }

  function openPalette() {
    openModal(s('paletteTitle'), `
      <div class="field"><input id="paletteInput" dir="auto"
        placeholder="${esc(s('paletteHint'))}" autocomplete="off"></div>
      <div class="palette-list" id="paletteList"></div>`, body => {
      const input = body.querySelector('#paletteInput');
      const list = body.querySelector('#paletteList');
      let items = [];
      let index = 0;
      const paint = () => {
        list.querySelectorAll('.palette-item').forEach((element, position) =>
          element.classList.toggle('active', position === index));
      };
      const run = id => {
        closeModal();
        runCommand(id);
      };
      const render = () => {
        const query = input.value.trim().replace(/^\//, '').toLowerCase();
        items = commandList().filter(command => !query ||
          command.id.includes(query) || command.label.toLowerCase().includes(query));
        index = 0;
        list.innerHTML = items.length
          ? items.map((command, position) => `
              <button type="button" class="palette-item ${position === 0 ? 'active' : ''}"
                data-palette="${esc(command.id)}">
                <span class="mono" dir="ltr">/${esc(command.id)}</span>
                <span>${esc(command.label)}</span>
              </button>`).join('')
          : `<div class="hint">${esc(s('paletteEmpty'))}</div>`;
        list.querySelectorAll('[data-palette]').forEach(button =>
          button.addEventListener('click', () => run(button.dataset.palette)));
      };
      input.addEventListener('input', render);
      input.addEventListener('keydown', event => {
        if (event.key === 'Enter') {
          event.preventDefault();
          if (items[index]) run(items[index].id);
        } else if (event.key === 'ArrowDown') {
          event.preventDefault();
          index = Math.min(index + 1, items.length - 1);
          paint();
        } else if (event.key === 'ArrowUp') {
          event.preventDefault();
          index = Math.max(index - 1, 0);
          paint();
        }
      });
      render();
      input.focus();
    });
  }

  let slashIndex = 0;
  let slashItems = [];

  function slashMatches(value) {
    const match = /^\/([a-z-]*)$/i.exec((value || '').trim());
    if (!match) return null;
    const query = match[1].toLowerCase();
    return commandList().filter(command => !query ||
      command.id.startsWith(query) || command.label.toLowerCase().includes(query));
  }

  function renderSlashMenu() {
    const menu = $('#slashMenu');
    const input = $('#chatInput');
    if (!menu || !input) return;
    const items = slashMatches(input.value) || [];
    slashItems = items;
    slashIndex = 0;
    if (items.length === 0) {
      menu.hidden = true;
      menu.innerHTML = '';
      return;
    }
    menu.innerHTML = items.slice(0, 6).map((command, position) => `
      <button type="button" class="slash-item ${position === 0 ? 'active' : ''}"
        data-slash="${esc(command.id)}">
        <span class="mono" dir="ltr">/${esc(command.id)}</span>
        <span>${esc(command.label)}</span>
      </button>`).join('');
    menu.hidden = false;
    menu.querySelectorAll('[data-slash]').forEach(button =>
      button.addEventListener('mousedown', event => {
        event.preventDefault();
        runSlash(button.dataset.slash);
      }));
  }

  function runSlash(id) {
    const input = $('#chatInput');
    if (input) { input.value = ''; input.style.height = ''; }
    chat.draft = '';
    renderSlashMenu();
    runCommand(id);
  }

  function openProjectModal(project) {
    const p = project || { name: '', workspacePath: '', model: '', instructions: '', contextFiles: [] };
    openModal(project ? s('edit') : s('add'), `
      <form id="projectForm" class="stack">
        <div class="field"><label>${esc(s('name'))}</label>
          <input name="name" value="${esc(p.name)}" required></div>
        <div class="field"><label>${esc(s('workspace'))}</label>
          <input name="workspacePath" dir="ltr" value="${esc(p.workspacePath || '')}"></div>
        <div class="field"><label>${esc(s('model'))}</label>
          <input name="model" dir="ltr" value="${esc(p.model || '')}"></div>
        <div class="field"><label>${esc(s('instructions'))}</label>
          <textarea name="instructions" rows="4">${esc(p.instructions || '')}</textarea></div>
        <div class="field"><label>${esc(s('contextFiles'))}</label>
          <input name="contextFiles" dir="ltr" value="${esc((p.contextFiles || []).join(', '))}"></div>
        <div class="row"><button class="btn primary" type="submit">${esc(s('save'))}</button></div>
      </form>`, inner => {
      $('#projectForm', inner).addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/projects', { method: 'POST', body: {
            id: p.id || '',
            name: form.name.value,
            workspacePath: form.workspacePath.value,
            model: form.model.value,
            instructions: form.instructions.value,
            contextFiles: form.contextFiles.value.split(',').map(x => x.trim()).filter(Boolean)
          } });
          closeModal();
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
    });
  }

  function openSkillModal(data) {
    const skill = (data && data.skill) || { name: '', description: '', enabled: true };
    const instructions = (data && data.instructions) || '';
    openModal(s('tabSkills'), `
      <form id="skillForm" class="stack">
        <div class="field"><label>${esc(s('name'))}</label>
          <input name="name" value="${esc(skill.name)}" required></div>
        <div class="field"><label>${esc(s('description'))}</label>
          <input name="description" value="${esc(skill.description || '')}"></div>
        <div class="field"><label>SKILL.md</label>
          <textarea name="instructions" rows="10">${esc(instructions)}</textarea></div>
        <label class="check"><input type="checkbox" name="enabled" ${skill.enabled ? 'checked' : ''}>
          <span>${esc(s('enabled'))}</span></label>
        <div class="row"><button class="btn primary" type="submit">${esc(s('save'))}</button></div>
      </form>`, inner => {
      $('#skillForm', inner).addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          if (data && data.skill && data.skill.id) {
            await api('/admin/api/skills/' + encodeURIComponent(data.skill.id), { method: 'PUT', body: {
              name: form.name.value,
              description: form.description.value,
              instructions: form.instructions.value,
              enabled: form.enabled.checked
            } });
          } else {
            await api('/admin/api/skills', { method: 'POST', body: {
              name: form.name.value,
              description: form.description.value,
              instructions: form.instructions.value
            } });
          }
          closeModal();
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
    });
  }

  function bindTools() {
    $('#docForm')?.addEventListener('submit', async event => {
      event.preventDefault();
      const form = event.target;
      const out = $('#docResult');
      out.textContent = s('working');
      try {
        const payload = { title: form.title.value, body: form.body.value };
        const data = form.kind.value === 'html'
          ? await api('/admin/api/tools/visualize', { method: 'POST', body: payload })
          : await api('/admin/api/tools/generate',
            { method: 'POST', body: { ...payload, kind: form.kind.value } });
        if (data.ok === false) {
          out.innerHTML = `<span class="bad">${esc(data.error || 'error')}</span>`;
          return;
        }
        out.innerHTML = `<span class="ok">${esc(data.verify || data.path)}</span>`;
        toast(s('generated'));
        await route();
      } catch (err) {
        out.innerHTML = `<span class="bad">${esc(errorText(err))}</span>`;
      }
    });
    $$('[data-file]').forEach(button =>
      button.addEventListener('click', () => downloadFile(button.dataset.file, button.dataset.name)));
    $('#webSearchBtn')?.addEventListener('click', async () => {
      const query = $('#webQuery').value.trim();
      if (!query) return;
      const box = $('#webResults');
      box.innerHTML = `<div class="empty">${esc(s('loading'))}</div>`;
      try {
        const data = await api('/admin/api/web/search?q=' + encodeURIComponent(query));
        if (!data.ok) {
          box.innerHTML = `<div class="notice bad">${esc(errorText({ data: { error: data.error } }))}</div>`;
          return;
        }
        const results = data.results || [];
        box.innerHTML = results.length ? results.map(result => `
          <div class="node-row"><div class="node-main">
            <a href="${esc(result.url)}" target="_blank" rel="noreferrer"><strong>${esc(result.title)}</strong></a>
            <span class="hint">${esc(result.snippet || '')}</span>
            <span class="hint" dir="ltr">${esc(result.url)}${result.published ? ' · ' + esc(result.published) : ''}</span>
          </div></div>`).join('') : emptyBox(s('noResults'));
      } catch (err) {
        box.innerHTML = `<div class="notice bad">${esc(errorText(err))}</div>`;
      }
    });
    $('#imageBtn')?.addEventListener('click', async () => {
      const promptText = $('#imagePrompt').value.trim();
      if (!promptText) return;
      const out = $('#imageResult');
      out.textContent = s('working');
      try {
        const data = await api('/admin/api/images', { method: 'POST', body: {
          prompt: promptText,
          providerId: $('#imageProvider').value,
          model: $('#imageModel').value
        } });
        if (!data.ok) {
          out.innerHTML = `<span class="bad">${esc(errorText({ data: { error: data.error } }))}</span>`;
          return;
        }
        out.innerHTML = `<img src="/admin/api/files?path=${encodeURIComponent(data.path)}" alt="" style="max-width:100%;border-radius:12px">`;
      } catch (err) {
        out.innerHTML = `<span class="bad">${esc(errorText(err))}</span>`;
      }
    });
    $('#voiceSpeak')?.addEventListener('click', async () => {
      try {
        await api('/admin/api/voice/speak',
          { method: 'POST', body: { text: $('#voiceText').value } });
      } catch (err) { toast(errorText(err), true); }
    });
    $('#voiceWav')?.addEventListener('click', async () => {
      try {
        const data = await api('/admin/api/voice/wav',
          { method: 'POST', body: { text: $('#voiceText').value } });
        downloadFile(data.path, 'speech.wav');
      } catch (err) { toast(errorText(err), true); }
    });
  }

  const emptyBox = text => `<div class="empty">${esc(text)}</div>`;
  const healthText = h => ({
    ok: s('healthy'), warning: s('warning'), error: s('error'), disabled: s('error'), unknown: s('unknown')
  }[h] || h);
  const healthClass = h => h === 'ok' ? 'ok' : (h === 'warning' ? 'warn' : (h === 'error' ? 'bad' : 'muted'));

  const fmtTime = unix => {
    if (!unix) return '—';
    return new Date(unix).toLocaleString(MR.lang === 'en' ? 'en-GB' : 'fa-IR',
      { month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' });
  };

  // ---------- shell ----------
  const pages = ['chat', 'cowork', 'computer', 'tools', 'search', 'settings'];
  const renderers = {
    chat: pageChat,
    cowork: pageCowork,
    computer: pageComputer,
    tools: pageTools,
    search: pageSearch,
    settings: pageSettingsHub
  };
  let settingsTab = 'connections';
  let usageDays = 30;
  let streamWatch = 0;

  /// Keeps the transcript in sync when a reply was still streaming while the
  /// user was on another page.
  function watchStreaming() {
    if (streamWatch) return;
    streamWatch = setInterval(async () => {
      if (chat.busy) return;
      clearInterval(streamWatch);
      streamWatch = 0;
      if (currentPage === 'chat') await refreshMessages(true);
    }, 1200);
  }

  function renderSidebar() {
    const list = $('#chatList');
    if (list) {
      // The conversation list stays available on every page: opening
      // Settings must never look like chat was switched off.
      list.hidden = false;
      list.innerHTML = chatListHtml();
      bindChatList();
    }
    $('#navChat')?.classList.toggle('active', currentPage === 'chat');
    $('#navCowork')?.classList.toggle('active', currentPage === 'cowork');
    $('#navComputer')?.classList.toggle('active', currentPage === 'computer');
    $('#navTools')?.classList.toggle('active', currentPage === 'tools');
    $('#navSearch')?.classList.toggle('active', currentPage === 'search');
    $('#openSettings')?.classList.toggle('active', currentPage === 'settings');
    const newChat = $('#chatNew');
    if (newChat) newChat.hidden = false;
  }

  async function route() {
    const raw = location.hash.replace(/^#\/?/, '');
    let page = raw;
    if (raw.startsWith('settings/')) {
      // Deep links such as #/settings/models open that tab directly.
      const tab = raw.slice('settings/'.length);
      if (tab) settingsTab = tab;
      page = 'settings';
    }
    currentPage = renderers[page] ? page : 'chat';
    if (currentPage !== 'cowork') stopCoworkPolling();
    if (currentPage !== 'computer') stopComputerTimers();
    if (!chat.conversations.length) refreshChatList();
    renderSidebar();
    $('#pageTitle').textContent = MR.k(currentPage);
    const status = $('#gwStatus');
    status.className = 'status ' + (overview.gatewayRunning ? 'on' : 'off');
    status.textContent = overview.gatewayRunning ? s('gatewayOn') : s('gatewayOff');
    const content = $('#content');
    content.classList.toggle('content-chat', currentPage === 'chat');
    content.classList.toggle('content-cowork', currentPage === 'cowork');
    content.innerHTML = `<div class="empty">${esc(s('loading'))}</div>`;
    try {
      content.innerHTML = await renderers[currentPage]();
      bindPage(currentPage);
      renderSidebar();
    } catch (err) {
      if (err.status === 401) return;
      content.innerHTML = `<div class="notice bad">${esc(errorText(err))}</div>`;
    }
  }

  async function reload() {
    const [nextState, nextOverview] = await Promise.all([
      api('/admin/api/state'),
      api('/admin/api/overview')
    ]);
    state = nextState;
    overview = nextOverview;
    $('#portPill').textContent = 'LOCAL · :' + (overview.port || session.port || '');
    $('#ver').textContent = 'v' + (overview.version || session.version || '');
    if (state.settings && state.settings.language && state.settings.language !== MR.lang) {
      MR.lang = state.settings.language;
    }
  }

  async function loadPresets() {
    if (presets.length) return presets;
    const data = await api('/admin/api/presets');
    presets = data.presets || [];
    return presets;
  }

  // ---------- page: cowork ----------
  const coworkStatus = status => ({
    queued: s('coworkStatusQueued'),
    planning: s('coworkStatusPlanning'),
    running: s('coworkStatusRunning'),
    done: s('coworkStatusDone'),
    failed: s('coworkStatusFailed'),
    killed: s('coworkStatusKilled')
  }[status] || status);

  const coworkBadge = task => task.status === 'done'
    ? (task.reviewPass ? 'ok' : 'warn')
    : (task.status === 'failed' ? 'bad' : (task.status === 'running' ? 'warn' : 'muted'));

  const coworkTone = status => ({
    queued: 'muted',
    planning: 'warn',
    running: 'warn',
    done: 'ok',
    failed: 'bad',
    killed: 'muted'
  }[status] || 'muted');

  const coworkLive = run => !!run && ['queued', 'planning', 'running'].includes(run.status);

  const coworkTime = unix => {
    if (!unix) return '';
    const diff = Math.round((Date.now() - unix) / 1000);
    const rtf = new Intl.RelativeTimeFormat(MR.lang === 'en' ? 'en' : 'fa', { numeric: 'auto' });
    if (diff < 60) return rtf.format(-diff, 'second');
    if (diff < 3600) return rtf.format(-Math.round(diff / 60), 'minute');
    if (diff < 86400) return rtf.format(-Math.round(diff / 3600), 'hour');
    return rtf.format(-Math.round(diff / 86400), 'day');
  };

  function coworkRunsHtml() {
    if (!cowork.runs.length) return `<div class="cw-rail-empty">${esc(s('coworkNoRuns'))}</div>`;
    const query = (cowork.filter || '').trim().toLowerCase();
    const runs = query
      ? cowork.runs.filter(run => (run.title + ' ' + run.goal).toLowerCase().includes(query))
      : cowork.runs;
    if (!runs.length) return `<div class="cw-rail-empty">${esc(s('coworkNoMatch'))}</div>`;
    return runs.map(run => `
      <button class="cw-run ${run.id === cowork.activeId ? 'active' : ''}"
        data-cowork-open="${esc(run.id)}" type="button">
        <span class="cw-dot ${coworkTone(run.status)}" title="${esc(coworkStatus(run.status))}"></span>
        <span class="cw-run-body">
          <span class="cw-run-title">${esc(run.title)}</span>
          <span class="cw-run-meta">${esc(coworkStatus(run.status))} · ${esc(coworkTime(run.updatedAt || run.createdAt))}</span>
        </span>
      </button>`).join('');
  }

  function diffHtml(diff) {
    return diff.split('\n').map(line => {
      const cls = (line.startsWith('+++') || line.startsWith('---')) ? 'meta'
        : line.startsWith('@@') ? 'hunk'
          : line.startsWith('+') ? 'add'
            : line.startsWith('-') ? 'del' : '';
      return `<span class="dl ${cls}">${esc(line) || ' '}</span>`;
    }).join('\n');
  }

  function changeHtml(change) {
    const counts = change.created
      ? `<span class="chip">${esc(s('changeCreated'))}</span>`
      : `<span class="chip mono" dir="ltr">+${change.added} -${change.removed}</span>`;
    const action = change.reverted
      ? `<span class="chip">${esc(s('changeReverted'))}</span>`
      : `<button class="btn small" data-change-revert="${esc(change.id)}" type="button">${esc(s('changeRevert'))}</button>`;
    return `
      <div class="change-row">
        <div class="row" style="justify-content:space-between;gap:.5rem;flex-wrap:wrap">
          <span class="mono" dir="ltr">${esc(change.path)}</span>
          <span class="row" style="gap:.4rem">${counts}${action}</span>
        </div>
        ${change.diff ? `<details><summary>diff</summary><pre class="diff">${diffHtml(change.diff)}</pre></details>` : ''}
      </div>`;
  }

  function coworkTaskCard(task) {
    return `
      <article class="cw-task ${coworkBadge(task)}">
        <div class="cw-task-head">
          <span class="cw-dot ${coworkTone(task.status)}"></span>
          <strong>${esc(task.title)}</strong>
          <span class="cw-task-state">${esc(coworkStatus(task.status))}</span>
        </div>
        ${task.acceptance ? `<p class="cw-task-accept">${esc(s('coworkAcceptance'))}: ${esc(task.acceptance)}</p>` : ''}
        ${task.output ? `<details class="cw-fold"><summary>${esc(s('coworkOutput'))}</summary>
          <pre>${esc(task.output)}</pre></details>` : ''}
        ${task.review ? `<div class="cw-review ${task.reviewPass ? 'ok' : 'warn'}">
          <span class="cw-review-tag">${esc(s('coworkReview'))}${task.reviewPass ? ' ✓' : ''}</span>
          <p>${esc(task.review)}</p></div>` : ''}
        <div class="cw-task-foot">${esc(task.steps)} ${esc(s('coworkSteps'))}</div>
      </article>`;
  }

  function coworkDetailHtml(run, tasks, changes) {
    const total = tasks.length;
    const finished = tasks.filter(task => task.status === 'done' || task.status === 'failed').length;
    const percent = total ? Math.round(finished / total * 100) : 0;
    const cards = total
      ? tasks.map(coworkTaskCard).join('')
      : `<div class="cw-thinking"><span class="cw-spinner"></span>${esc(s('coworkStatusPlanning'))}</div>`;
    const changeBlock = (changes || []).length ? `
        <section class="cw-section">
          <div class="cw-section-head">
            <span class="eyebrow">${esc(s('changesTitle'))}</span>
            <span class="chip mono" dir="ltr">${changes.length}</span>
          </div>
          <div class="cowork-changes">${changes.map(changeHtml).join('')}</div>
        </section>` : '';
    return `
      <div class="cw-thread-inner">
        <div class="cw-msg user">
          <div class="cw-bubble">
            <div class="cw-msg-role">${esc(s('coworkGoal'))}</div>
            <p>${esc(run.goal)}</p>
          </div>
        </div>
        <div class="cw-msg assistant">
          <div class="cw-avatar">✦</div>
          <div class="cw-msg-main">
            <div class="cw-msg-role">
              <span>${esc(s('coworkTasks'))}</span>
              <span class="cw-progress-label" dir="ltr">${finished}/${total || '…'}</span>
            </div>
            <div class="cw-progress"><span style="width:${percent}%"></span></div>
            <div class="cw-tasks">${cards}</div>
            ${changeBlock}
            ${run.report ? `<section class="cw-section">
              <div class="cw-section-head"><span class="eyebrow">${esc(s('coworkReport'))}</span></div>
              <pre class="cw-report">${esc(run.report)}</pre></section>` : ''}
          </div>
        </div>
      </div>`;
  }

  function coworkHeadHtml(run) {
    if (!run) {
      return `<div class="cw-head-title"><h2>${esc(s('cowork'))}</h2></div>
        <div class="cw-head-actions"></div>`;
    }
    return `
      <div class="cw-head-title">
        <h2 title="${esc(run.title)}">${esc(run.title)}</h2>
        <div class="cw-head-chips">
          <span class="badge ${coworkTone(run.status)}">${esc(coworkStatus(run.status))}</span>
          <span class="chip mono" dir="ltr">${esc(run.model)}</span>
          <span class="chip mono cw-path" dir="ltr" title="${esc(run.workspace)}">${esc(run.workspace)}</span>
        </div>
      </div>
      <div class="cw-head-actions">
        <button class="icon-btn" id="coworkToolsBtn" type="button"
          title="${esc(s('coworkTools'))}" aria-label="${esc(s('coworkTools'))}">⌨</button>
        <button class="icon-btn" id="coworkCopyReport" type="button"
          title="${esc(s('coworkCopyReport'))}" aria-label="${esc(s('coworkCopyReport'))}">⧉</button>
        ${coworkLive(run) ? `<button class="icon-btn danger" id="coworkKill" type="button"
          title="${esc(s('coworkKill'))}" aria-label="${esc(s('coworkKill'))}">■</button>` : ''}
        <button class="icon-btn danger" id="coworkDelete" type="button"
          title="${esc(s('delete'))}" aria-label="${esc(s('delete'))}">🗑</button>
      </div>`;
  }

  function coworkWelcomeHtml() {
    const suggestions = [s('coworkSug1'), s('coworkSug2'), s('coworkSug3')];
    return `
      <div class="cw-welcome">
        <img src="/assets/MinuAI-symbol.png" alt="" width="64" height="64">
        <h2>${esc(s('coworkWelcomeTitle'))}</h2>
        <p class="hint">${esc(s('coworkWelcomeText'))}</p>
        <div class="cw-suggest">
          ${suggestions.map(text =>
            `<button class="cw-sug" type="button" data-cowork-sug="${esc(text)}">${esc(text)}</button>`).join('')}
        </div>
      </div>`;
  }

  function coworkComposerHtml() {
    const options = `<option value="auto">${esc(s('modelAuto'))}</option>` +
      cowork.models.map(m =>
        `<option value="${esc(m.id)}">${esc(m.display || m.id)}</option>`).join('');
    const disabled = cowork.models.length ? '' : 'disabled';
    const parallel = [1, 2, 3, 4].map(n =>
      `<option value="${n}" ${n === 2 ? 'selected' : ''}>${n}</option>`).join('');
    const workspace = cowork.detail?.run?.workspace || cowork.terminal.workspace || '';
    return `
      <form class="cw-composer" id="coworkForm">
        <textarea id="coworkGoal" name="goal" rows="1" aria-label="${esc(s('coworkGoal'))}"
          placeholder="${esc(s('coworkGoalHint'))}" ${disabled}></textarea>
        <div class="composer-bar">
          <div class="composer-tools">
            <button class="composer-icon" id="coworkPickFolder" type="button"
              title="${esc(s('coworkPickFolder'))}" aria-label="${esc(s('coworkPickFolder'))}">📁</button>
            <input class="mini cw-workspace" id="coworkWorkspace" name="workspace" dir="ltr"
              list="coworkWorkspaces" placeholder="C:\\work\\project" aria-label="${esc(s('coworkWorkspace'))}"
              title="${esc(s('coworkWorkspaceHint'))}" value="${esc(workspace)}">
            <datalist id="coworkWorkspaces">${cowork.recentWorkspaces.map(w =>
              `<option value="${esc(w)}"></option>`).join('')}</datalist>
            <select id="coworkModel" name="model" class="mini" aria-label="${esc(s('model'))}"
              title="${esc(s('model'))}" ${disabled}>${options ||
              `<option value="">${esc(s('coworkNoModel'))}</option>`}</select>
            <select id="coworkParallel" name="maxParallel" class="mini"
              aria-label="${esc(s('coworkParallel'))}" title="${esc(s('coworkParallel'))}">${parallel}</select>
            <label class="cw-check" title="${esc(s('coworkAllowShell'))}">
              <input type="checkbox" name="allowShell"><span>${esc(s('coworkShell'))}</span></label>
          </div>
          <div class="composer-actions">
            <button class="composer-send" id="coworkSend" type="submit"
              title="${esc(s('coworkStart'))}" aria-label="${esc(s('coworkStart'))}" ${disabled}>↑</button>
          </div>
        </div>
      </form>`;
  }

  function coworkToolsHtml() {
    return `
      <div class="cw-drawer" id="coworkTools" hidden>
        <div class="cw-drawer-head">
          <strong>${esc(s('coworkTools'))}</strong>
          <button class="icon-btn" id="coworkToolsClose" type="button"
            title="${esc(s('coworkClose'))}" aria-label="${esc(s('coworkClose'))}">×</button>
        </div>
        <div class="cw-drawer-body">
          <form id="terminalForm" class="cw-term-form">
            <div class="field"><label>${esc(s('coworkWorkspace'))}</label>
              <input name="workspace" dir="ltr" placeholder="C:\\work\\project"
                aria-label="${esc(s('coworkWorkspace'))}"
                value="${esc(cowork.terminal.workspace || cowork.detail?.run?.workspace || '')}"></div>
            <div class="field"><label>${esc(s('terminalRun'))}</label>
              <input name="command" dir="ltr" placeholder="dir"
                aria-label="${esc(s('terminalRun'))}"></div>
            <div class="row">
              <button class="btn small" type="submit">${esc(s('terminalRun'))}</button>
              <button class="btn small" id="gitCheck" type="button">${esc(s('gitCheck'))}</button>
            </div>
            <p class="hint">${esc(s('terminalHint'))}</p>
          </form>
          <pre id="terminalOutput" class="terminal" dir="ltr">${esc(cowork.terminal.output || s('terminalEmpty'))}</pre>
          <div id="gitBox" class="hint"></div>
        </div>
      </div>`;
  }

  async function pageCowork() {
    const [runsData, modelsData] = await Promise.all([
      api('/admin/api/cowork/runs'),
      api('/admin/api/chat/models')
    ]);
    cowork.runs = runsData.runs || [];
    cowork.models = modelsData.models || [];
    if (cowork.fresh) {
      cowork.fresh = false;
      cowork.activeId = '';
    } else {
      if (cowork.activeId && !cowork.runs.some(run => run.id === cowork.activeId)) cowork.activeId = '';
      if (!cowork.activeId && cowork.runs.length) cowork.activeId = cowork.runs[0].id;
    }

    let detail = coworkWelcomeHtml();
    let head = coworkHeadHtml(null);
    if (cowork.activeId) {
      try {
        const base = '/admin/api/cowork/runs/' + encodeURIComponent(cowork.activeId);
        const [data, changeData] = await Promise.all([api(base), api(base + '/changes')]);
        cowork.detail = data;
        cowork.changes = changeData.changes || [];
        detail = coworkDetailHtml(data.run, data.tasks, cowork.changes);
        head = coworkHeadHtml(data.run);
      } catch {
        cowork.activeId = '';
      }
    }

    return `
      <section class="cowork-shell">
        <aside class="cw-rail">
          <div class="cw-rail-head">
            <button class="btn primary wide" id="coworkNew" type="button">＋ ${esc(s('coworkNew'))}</button>
          </div>
          <div class="cw-rail-search">
            <input id="coworkSearch" type="search" value="${esc(cowork.filter || '')}"
              placeholder="${esc(s('coworkSearch'))}" aria-label="${esc(s('coworkSearch'))}">
          </div>
          <div class="cw-rail-list" id="coworkRuns">${coworkRunsHtml()}</div>
        </aside>
        <section class="cw-thread">
          <header class="cw-head" id="coworkHead">${head}</header>
          <div class="cw-body" id="coworkDetail">${detail}</div>
          <div class="cw-dock">${coworkComposerHtml()}</div>
          ${coworkToolsHtml()}
        </section>
      </section>`;
  }

  function bindCoworkRuns() {
    $$('[data-cowork-open]').forEach(button => button.addEventListener('click', async () => {
      cowork.activeId = button.dataset.coworkOpen;
      await route();
    }));
  }

  function bindCoworkHead() {
    $('#coworkKill')?.addEventListener('click', async () => {
      try {
        await api('/admin/api/cowork/runs/' + encodeURIComponent(cowork.activeId) + '/kill',
          { method: 'POST', body: {} });
        toast(s('coworkKilled'));
        await pollCowork();
      } catch (err) { toast(errorText(err), true); }
    });
    $('#coworkDelete')?.addEventListener('click', async () => {
      if (!confirm(s('coworkDeleteQ'))) return;
      try {
        await api('/admin/api/cowork/runs/' + encodeURIComponent(cowork.activeId),
          { method: 'DELETE' });
        cowork.activeId = '';
        cowork.detail = null;
        toast(s('deleted'));
        await route();
      } catch (err) { toast(errorText(err), true); }
    });
    $('#coworkCopyReport')?.addEventListener('click', () => {
      const run = cowork.detail?.run;
      if (!run) return;
      const tasks = (cowork.detail?.tasks || []).map(task =>
        `## ${task.title} [${task.status}]\n${task.output || ''}`).join('\n\n');
      copy([run.title, '', run.goal, '', tasks, '', run.report || ''].join('\n'));
    });
    const drawer = $('#coworkTools');
    $('#coworkToolsBtn')?.addEventListener('click', () => {
      if (!drawer) return;
      drawer.hidden = !drawer.hidden;
      if (!drawer.hidden) drawer.querySelector('input[name=command]')?.focus();
    });
    $('#coworkToolsClose')?.addEventListener('click', () => {
      if (drawer) drawer.hidden = true;
    });
  }

  function bindCoworkDetail() {
    $$('[data-change-revert]').forEach(button => button.addEventListener('click', async () => {
      if (!confirm(s('changeRevertConfirm'))) return;
      try {
        await api('/admin/api/checkpoints/' +
          encodeURIComponent(button.dataset.changeRevert) + '/revert',
          { method: 'POST', body: {} });
        toast(s('changeReverted'));
        await pollCowork();
      } catch (err) { toast(errorText(err), true); }
    }));
  }

  function autosizeCoworkGoal() {
    const el = $('#coworkGoal');
    if (!el) return;
    el.style.height = 'auto';
    el.style.height = Math.min(el.scrollHeight, 220) + 'px';
  }

  function rememberWorkspace(path) {
    if (!path) return;
    cowork.terminal.workspace = path;
    cowork.recentWorkspaces = [path,
      ...cowork.recentWorkspaces.filter(item => item !== path)].slice(0, 8);
  }

  function bindCowork() {
    bindCoworkRuns();
    bindCoworkHead();
    bindCoworkDetail();
    autosizeCoworkGoal();
    const body = $('#coworkDetail');
    if (body && cowork.activeId) body.scrollTop = body.scrollHeight;

    $('#coworkNew')?.addEventListener('click', async () => {
      cowork.fresh = true;
      cowork.activeId = '';
      cowork.detail = null;
      cowork.changes = [];
      await route();
      setTimeout(() => $('#coworkGoal')?.focus(), 30);
    });
    $('#coworkSearch')?.addEventListener('input', event => {
      cowork.filter = event.target.value;
      const list = $('#coworkRuns');
      if (list) {
        list.innerHTML = coworkRunsHtml();
        bindCoworkRuns();
      }
    });
    $$('[data-cowork-sug]').forEach(button => button.addEventListener('click', () => {
      const goal = $('#coworkGoal');
      if (!goal) return;
      goal.value = button.dataset.coworkSug;
      autosizeCoworkGoal();
      goal.focus();
    }));
    $('#coworkGoal')?.addEventListener('input', autosizeCoworkGoal);
    $('#coworkGoal')?.addEventListener('keydown', event => {
      if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
        event.preventDefault();
        $('#coworkForm')?.requestSubmit();
      }
    });
    $('#coworkPickFolder')?.addEventListener('click', async () => {
      try {
        const result = await api('/admin/api/host/pick-folder', { method: 'POST', body: {} });
        if (result.path) {
          const input = $('#coworkWorkspace');
          if (input) input.value = result.path;
          rememberWorkspace(result.path);
        }
      } catch (err) { toast(errorText(err), true); }
    });
    $('#terminalForm')?.addEventListener('submit', async event => {
      event.preventDefault();
      const form = event.target;
      const workspace = form.workspace.value.trim();
      const command = form.command.value.trim();
      if (!workspace) { toast(s('coworkWorkspaceRequired'), true); return; }
      if (!command) { toast(s('terminalEmpty'), true); return; }
      rememberWorkspace(workspace);
      const out = $('#terminalOutput');
      if (out) out.textContent = '…';
      try {
        const result = await api('/admin/api/shell/run',
          { method: 'POST', body: { workspace, command } });
        cowork.terminal.output = result.output || '';
      } catch (err) {
        cowork.terminal.output = errorText(err);
      }
      if (out) out.textContent = cowork.terminal.output;
    });
    async function loadGitPanel() {
      const form = $('#terminalForm');
      const workspace = (form?.querySelector('[name=workspace]')?.value || '').trim();
      const box = $('#gitBox');
      if (!box) return;
      if (!workspace) { box.textContent = s('coworkWorkspaceRequired'); return; }
      box.textContent = s('loading');
      try {
        const [result, brData] = await Promise.all([
          api('/admin/api/git/status?workspace=' + encodeURIComponent(workspace)),
          api('/admin/api/git/branches?workspace=' + encodeURIComponent(workspace)).catch(() => ({ available: false, branches: [] }))
        ]);
        if (!result.available) {
          box.textContent = result.error === 'git_not_installed'
            ? s('gitNotInstalled') : (result.error || '');
          return;
        }
        if (result.error) { box.textContent = result.error; return; }
        const entries = result.entries || [];
        const branches = brData.branches || [];
        const branchOptions = branches.map(b =>
          `<option value="${esc(b.name)}"${b.current ? ' selected' : ''}>${esc(b.name)}</option>`
        ).join('');
        box.innerHTML =
          `<div class="row" style="gap:6px;flex-wrap:wrap;margin-bottom:6px">` +
            `<strong dir="ltr">${esc(result.branch || '')}</strong>` +
            `<button class="btn small" id="gitDiffAll" type="button">${esc(s('gitDiff'))}</button>` +
          `</div>` +
          (branches.length
            ? `<div class="row" style="gap:6px;flex-wrap:wrap;margin-bottom:6px">` +
                `<select id="gitBranchSelect" dir="ltr" aria-label="${esc(s('gitBranch'))}">${branchOptions}</select>` +
                `<input id="gitBranchInput" dir="ltr" placeholder="${esc(s('gitBranchNew'))}" style="flex:1;min-width:120px">` +
                `<button class="btn small" id="gitBranchGo" type="button">${esc(s('gitBranchSwitch'))}</button>` +
              `</div>`
            : `<div class="row" style="gap:6px;flex-wrap:wrap;margin-bottom:6px">` +
                `<input id="gitBranchInput" dir="ltr" placeholder="${esc(s('gitBranchNew'))}" style="flex:1;min-width:120px">` +
                `<button class="btn small" id="gitBranchGo" type="button">${esc(s('gitBranchSwitch'))}</button>` +
              `</div>`) +
          (entries.length
            ? `<ul style="margin:6px 0;padding-inline-start:18px">${entries.map(entry =>
                `<li style="margin:3px 0">` +
                  `<span class="mono" dir="ltr">${esc(entry.code)}</span> ` +
                  `<span dir="ltr">${esc(entry.path)}</span> ` +
                  `<button class="btn small" type="button" data-git-diff="${esc(entry.path)}">${esc(s('gitDiff'))}</button> ` +
                  `<button class="btn small" type="button" data-git-restore="${esc(entry.path)}">${esc(s('gitRestore'))}</button>` +
                `</li>`
              ).join('')}</ul>` +
              `<div class="row" style="gap:6px;flex-wrap:wrap;margin-top:6px">` +
                `<input id="gitCommitMsg" placeholder="${esc(s('gitCommitMsg'))}" style="flex:1;min-width:140px">` +
                `<button class="btn small" id="gitCommitBtn" type="button">${esc(s('gitCommit'))}</button>` +
              `</div>`
            : `<div>${esc(s('gitClean'))}</div>`) +
          `<pre id="gitDiffOut" class="terminal" dir="ltr" style="display:none;margin-top:6px"></pre>`;

        const showDiff = async (path) => {
          const out = $('#gitDiffOut');
          if (!out) return;
          out.style.display = 'block';
          out.textContent = s('loading');
          try {
            const url = '/admin/api/git/diff?workspace=' + encodeURIComponent(workspace) +
              (path ? '&path=' + encodeURIComponent(path) : '');
            const d = await api(url);
            out.textContent = d.diff ? d.diff : (d.error || s('gitDiffEmpty'));
          } catch (err) {
            out.textContent = errorText(err);
          }
        };

        $('#gitDiffAll')?.addEventListener('click', () => showDiff(''));
        box.querySelectorAll('[data-git-diff]').forEach(btn =>
          btn.addEventListener('click', () => showDiff(btn.getAttribute('data-git-diff') || '')));
        box.querySelectorAll('[data-git-restore]').forEach(btn =>
          btn.addEventListener('click', async () => {
            const path = btn.getAttribute('data-git-restore') || '';
            if (!path) return;
            if (!confirm(s('gitRestoreConfirm').replace('{path}', path))) return;
            try {
              await api('/admin/api/git/restore', { method: 'POST', body: { workspace, path } });
              toast(s('gitRestoreDone'));
              await loadGitPanel();
            } catch (err) { toast(errorText(err), true); }
          }));
        $('#gitBranchGo')?.addEventListener('click', async () => {
          const typed = ($('#gitBranchInput')?.value || '').trim();
          const selected = ($('#gitBranchSelect')?.value || '').trim();
          const name = typed || selected;
          if (!name) return;
          const create = Boolean(typed && !branches.some(b => b.name === typed));
          try {
            await api('/admin/api/git/branch', { method: 'POST', body: { workspace, name, create } });
            await loadGitPanel();
          } catch (err) { toast(errorText(err), true); }
        });
        $('#gitCommitBtn')?.addEventListener('click', async () => {
          const message = ($('#gitCommitMsg')?.value || '').trim();
          if (!message) { toast(s('gitCommitMsg'), true); return; }
          try {
            await api('/admin/api/git/commit', {
              method: 'POST',
              body: { workspace, message, stageAll: true }
            });
            toast(s('gitCommitDone'));
            await loadGitPanel();
          } catch (err) { toast(errorText(err), true); }
        });
      } catch (err) { box.textContent = errorText(err); }
    }
    $('#gitCheck')?.addEventListener('click', loadGitPanel);
    $('#coworkForm')?.addEventListener('submit', async event => {
      event.preventDefault();
      const form = event.target;
      const goal = form.goal.value.trim();
      if (!goal) { toast(s('coworkGoalRequired'), true); return; }
      const workspace = form.workspace.value.trim();
      if (!workspace) { toast(s('coworkWorkspaceRequired'), true); return; }
      const send = $('#coworkSend');
      if (send) send.disabled = true;
      try {
        const created = await api('/admin/api/cowork/runs', {
          method: 'POST',
          body: {
            goal,
            workspace,
            model: form.model.value,
            maxParallel: Number(form.maxParallel.value) || 1,
            allowShell: form.allowShell.checked,
            language: MR.lang
          }
        });
        rememberWorkspace(workspace);
        cowork.activeId = created.run.id;
        toast(s('coworkStarted'));
        await route();
        startCoworkPolling();
      } catch (err) {
        if (send) send.disabled = false;
        toast(errorText(err), true);
      }
    });
    if (cowork.detail?.running) startCoworkPolling();
  }

  function startCoworkPolling() {
    if (cowork.timer) return;
    cowork.timer = setInterval(pollCowork, 1200);
  }

  function stopCoworkPolling() {
    if (!cowork.timer) return;
    clearInterval(cowork.timer);
    cowork.timer = null;
  }

  async function refreshCoworkRuns() {
    try {
      const data = await api('/admin/api/cowork/runs');
      cowork.runs = data.runs || [];
      const list = $('#coworkRuns');
      if (list) {
        const scroll = list.scrollTop;
        list.innerHTML = coworkRunsHtml();
        list.scrollTop = scroll;
        bindCoworkRuns();
      }
    } catch {
      // the next poll retries
    }
  }

  async function pollCowork() {
    if (!cowork.activeId) { stopCoworkPolling(); return; }
    try {
      const base = '/admin/api/cowork/runs/' + encodeURIComponent(cowork.activeId);
      const [data, changeData] = await Promise.all([api(base), api(base + '/changes')]);
      cowork.detail = data;
      cowork.changes = changeData.changes || [];
      const body = $('#coworkDetail');
      const head = $('#coworkHead');
      const follow = body ? body.scrollHeight - body.scrollTop - body.clientHeight < 160 : false;
      if (head) {
        head.innerHTML = coworkHeadHtml(data.run);
        bindCoworkHead();
      }
      if (body) {
        body.innerHTML = coworkDetailHtml(data.run, data.tasks, cowork.changes);
        bindCoworkDetail();
        if (follow) body.scrollTop = body.scrollHeight;
      }
      await refreshCoworkRuns();
      if (!data.running) stopCoworkPolling();
    } catch {
      stopCoworkPolling();
    }
  }

  // ---------- page: computer ----------
  const computerStatus = status => ({
    queued: s('computerStatusQueued'),
    running: s('computerStatusRunning'),
    done: s('computerStatusDone'),
    failed: s('computerStatusFailed'),
    killed: s('computerStatusKilled')
  }[status] || status);

  function parseConfirm(text) {
    try {
      const data = JSON.parse(text);
      return { actionId: data.actionId, tool: data.tool, description: data.description };
    } catch {
      return null;
    }
  }

  function computerRunsHtml() {
    if (!computer.runs.length) return emptyBox(s('computerNoRuns'));
    return computer.runs.map(run => `
      <div class="chat-item ${run.id === computer.activeId ? 'active' : ''}">
        <button class="chat-open" data-computer-open="${esc(run.id)}" type="button">
          <strong>${esc(run.goal)}</strong>
          <small>${esc(computerStatus(run.status))}</small>
        </button>
      </div>`).join('');
  }

  function computerDetailHtml(run, events) {
    const running = run.status === 'queued' || run.status === 'running';
    const pending = (events || [])
      .filter(event => event.type === 'confirm' && event.status === 'waiting')
      .map(event => parseConfirm(event.text))
      .filter(Boolean)
      .filter(item => !computer.resolved.has(item.actionId))
      .pop();
    const steps = (events || []).filter(event => event.type === 'step').slice(-40);

    const confirmBox = pending ? `
      <div class="computer-confirm">
        <div class="eyebrow">${esc(s('computerConfirm'))}</div>
        <p>${esc(s('computerConfirmHint'))}</p>
        <code dir="ltr">${esc(pending.description)}</code>
        <div class="row">
          <button class="btn primary small" id="computerApprove" type="button">${esc(s('computerApprove'))}</button>
          <button class="btn danger small" id="computerDeny" type="button">${esc(s('computerDeny'))}</button>
        </div>
      </div>` : '';

    return `
      <div class="card-head">
        <div>
          <h2>${esc(run.goal)}</h2>
          <div class="chips">
            <span class="chip">${esc(computerStatus(run.status))}</span>
            <span class="chip mono" dir="ltr">${esc(run.model)}</span>
            <span class="chip">${esc(run.mode === 'auto' ? s('computerModeAuto') : s('computerModeManual'))}</span>
            <span class="chip">${esc(run.vision ? s('computerVisionOn') : s('computerVisionOff'))}</span>
          </div>
        </div>
        <div class="row">
          ${running ? `<button class="btn danger small" id="computerKill" type="button">${esc(s('computerKill'))}</button>` : ''}
          <button class="btn small" id="computerDelete" type="button">${esc(s('delete'))}</button>
        </div>
      </div>
      ${confirmBox}
      <h3>${esc(s('computerSteps'))}</h3>
      <ul class="computer-steps">
        ${steps.length ? steps.map(step => `<li class="${step.status === 'ok' ? '' : 'bad'}">${esc(step.text)}</li>`).join('')
          : `<li class="muted">${esc(s('loading'))}</li>`}
      </ul>
      ${run.report ? `<div class="cowork-block"><div class="eyebrow">${esc(s('computerReport'))}</div>
        <pre>${esc(run.report)}</pre></div>` : ''}`;
  }

  async function pageComputer() {
    const [runsData, modelsData] = await Promise.all([
      api('/admin/api/computer/runs'),
      api('/admin/api/chat/models')
    ]);
    computer.runs = runsData.runs || [];
    computer.models = modelsData.models || [];
    if (computer.activeId && !computer.runs.some(run => run.id === computer.activeId)) computer.activeId = '';
    if (!computer.activeId && computer.runs.length) computer.activeId = computer.runs[0].id;

    const options = computer.models.map(m =>
      `<option value="${esc(m.id)}">${esc(m.display || m.id)}</option>`).join('');
    const disabled = computer.models.length ? '' : 'disabled';

    let detail = `<div class="empty">${esc(s('computerEmptyDetail'))}</div>`;
    if (computer.activeId) {
      try {
        const data = await api('/admin/api/computer/runs/' + encodeURIComponent(computer.activeId));
        computer.detail = data;
        detail = computerDetailHtml(data.run, data.events);
      } catch {
        computer.activeId = '';
      }
    }

    return `
    <section class="cowork-layout">
      <aside class="cowork-side card">
        <form id="computerForm" class="stack">
          <div class="field">
            <label>${esc(s('coworkGoal'))}</label>
            <textarea name="goal" rows="3" placeholder="${esc(s('computerGoalHint'))}" required></textarea>
          </div>
          <div class="field">
            <label for="computerModel">${esc(s('model'))}</label>
            <select id="computerModel" name="model" ${disabled}>${options ||
              `<option value="">${esc(s('computerNoModel'))}</option>`}</select>
          </div>
          <div class="field">
            <label for="computerMode">${esc(s('computerMode'))}</label>
            <select id="computerMode" name="mode">
              <option value="manual">${esc(s('computerModeManual'))}</option>
              <option value="auto">${esc(s('computerModeAuto'))}</option>
            </select>
            <p class="hint">${esc(s('computerAutoHint'))}</p>
          </div>
          <button class="btn primary wide" type="submit" ${disabled}>${esc(s('computerStart'))}</button>
        </form>
        <div class="card-head" style="margin:1rem 0 .4rem">
          <h3>${esc(s('computerRuns'))}</h3>
        </div>
        <div class="chat-list" id="computerRuns">${computerRunsHtml()}</div>
      </aside>
      <section class="cowork-main card" id="computerDetail">${detail}</section>
      <section class="card computer-screen-card">
        <div class="card-head">
          <h3>${esc(s('computerShot'))}</h3>
          <button class="btn small" id="computerShotRefresh" type="button">${esc(s('computerRefreshShot'))}</button>
        </div>
        <img id="computerShot" class="computer-shot" alt=""
             src="/admin/api/computer/screenshot?t=${Date.now()}">
      </section>
    </section>`;
  }

  function bindComputerRuns() {
    $$('[data-computer-open]').forEach(button => button.addEventListener('click', async () => {
      computer.activeId = button.dataset.computerOpen;
      computer.resolved = new Set();
      await route();
    }));
  }

  function bindComputerDetail() {
    $('#computerKill')?.addEventListener('click', async () => {
      try {
        await api('/admin/api/computer/runs/' + encodeURIComponent(computer.activeId) + '/kill',
          { method: 'POST', body: {} });
        toast(s('computerKilled'));
        await pollComputer();
      } catch (err) { toast(errorText(err), true); }
    });
    $('#computerDelete')?.addEventListener('click', async () => {
      if (!confirm(s('computerDeleteQ'))) return;
      try {
        await api('/admin/api/computer/runs/' + encodeURIComponent(computer.activeId),
          { method: 'DELETE' });
        computer.activeId = '';
        computer.detail = null;
        toast(s('deleted'));
        await route();
      } catch (err) { toast(errorText(err), true); }
    });

    const decide = async approve => {
      const events = computer.detail?.events || [];
      const pending = events
        .filter(event => event.type === 'confirm' && event.status === 'waiting')
        .map(event => parseConfirm(event.text))
        .filter(Boolean)
        .filter(item => !computer.resolved.has(item.actionId))
        .pop();
      if (!pending) return;
      computer.resolved.add(pending.actionId);
      try {
        await api('/admin/api/computer/runs/' + encodeURIComponent(computer.activeId) + '/confirm',
          { method: 'POST', body: { actionId: pending.actionId, approve } });
        await pollComputer();
      } catch (err) { toast(errorText(err), true); }
    };
    $('#computerApprove')?.addEventListener('click', () => decide(true));
    $('#computerDeny')?.addEventListener('click', () => decide(false));
  }

  function bindComputer() {
    bindComputerRuns();
    bindComputerDetail();
    $('#computerShotRefresh')?.addEventListener('click', refreshComputerShot);
    $('#computerForm')?.addEventListener('submit', async event => {
      event.preventDefault();
      const form = event.target;
      const goal = form.goal.value.trim();
      if (!goal) { toast(s('coworkGoalRequired'), true); return; }
      try {
        const created = await api('/admin/api/computer/runs', {
          method: 'POST',
          body: { goal, model: form.model.value, mode: form.mode.value, language: MR.lang }
        });
        computer.activeId = created.run.id;
        computer.resolved = new Set();
        toast(s('computerStarted'));
        await route();
      } catch (err) { toast(errorText(err), true); }
    });
    startComputerTimers();
  }

  function refreshComputerShot() {
    const img = $('#computerShot');
    if (img) img.src = '/admin/api/computer/screenshot?t=' + Date.now();
  }

  function startComputerTimers() {
    if (!computer.shotTimer) computer.shotTimer = setInterval(refreshComputerShot, 2500);
    if (computer.detail?.running && !computer.timer)
      computer.timer = setInterval(pollComputer, 1500);
  }

  function stopComputerTimers() {
    if (computer.shotTimer) { clearInterval(computer.shotTimer); computer.shotTimer = null; }
    if (computer.timer) { clearInterval(computer.timer); computer.timer = null; }
  }

  async function refreshComputerRuns() {
    try {
      const data = await api('/admin/api/computer/runs');
      computer.runs = data.runs || [];
      const list = $('#computerRuns');
      if (list) {
        list.innerHTML = computerRunsHtml();
        bindComputerRuns();
      }
    } catch {
      // the next poll retries
    }
  }

  async function pollComputer() {
    if (!computer.activeId) { stopComputerTimers(); return; }
    try {
      const data = await api('/admin/api/computer/runs/' + encodeURIComponent(computer.activeId));
      computer.detail = data;
      const box = $('#computerDetail');
      if (box) {
        box.innerHTML = computerDetailHtml(data.run, data.events);
        bindComputerDetail();
      }
      await refreshComputerRuns();
      if (!data.running && computer.timer) {
        clearInterval(computer.timer);
        computer.timer = null;
      }
    } catch {
      if (computer.timer) { clearInterval(computer.timer); computer.timer = null; }
    }
  }

  // ---------- chat extras ----------
  function fileToBase64(file) {
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result).split(',')[1] || '');
      reader.onerror = reject;
      reader.readAsDataURL(file);
    });
  }

  async function uploadFiles(files) {
    const list = Array.from(files || []);
    if (!list.length) return;
    try {
      if (!chat.activeId) {
        const created = await api('/admin/api/chat/conversations',
          { method: 'POST', body: { model: chat.model } });
        chat.activeId = created.conversation.id;
      }
      let uploaded = 0;
      for (const file of list) {
        const base64 = await fileToBase64(file);
        const data = await api(
          '/admin/api/chat/conversations/' + encodeURIComponent(chat.activeId) + '/attachments',
          { method: 'POST', body: { name: file.name, base64 } });
        chat.attachments.push(data.attachment);
        uploaded++;
      }
      toast(`${uploaded} ${s('attached')}`);
      await route();
    } catch (err) {
      toast(errorText(err), true);
    }
  }

  async function uploadChatAttachments(event) {
    const files = event.target.files;
    event.target.value = '';
    await uploadFiles(files);
  }

  function downloadFile(path, name) {
    const link = document.createElement('a');
    link.href = '/admin/api/files?path=' + encodeURIComponent(path);
    if (name) link.download = name;
    document.body.appendChild(link);
    link.click();
    link.remove();
  }

  async function exportChat(format) {
    if (!chat.activeId) { toast(s('emptyChat'), true); return; }
    try {
      const data = await api(
        '/admin/api/chat/conversations/' + encodeURIComponent(chat.activeId) + '/export',
        { method: 'POST', body: { format } });
      downloadFile(data.path, data.fileName);
      toast(s('exported'));
    } catch (err) {
      toast(errorText(err), true);
    }
  }

  function openSearchHit(hit) {
    const [kind, id] = String(hit.route || '').split('/');
    if (kind === 'chat') { chat.activeId = id; location.hash = '#/chat'; }
    else if (kind === 'cowork') { cowork.activeId = id; location.hash = '#/cowork'; }
    else if (kind === 'computer') { computer.activeId = id; location.hash = '#/computer'; }
    else if (kind === 'settings') { settingsTab = id || 'general'; location.hash = '#/settings'; }
    else { settingsTab = 'projects'; location.hash = '#/settings'; }
  }

  // ---------- page: tools ----------
  async function pageTools() {
    let files = [];
    let voice = { voices: [], recognizers: [], available: false };
    try { files = (await api('/admin/api/tools/files')).files || []; } catch { files = []; }
    try { voice = await api('/admin/api/voice'); } catch { /* keep defaults */ }
    const providers = state.providers.map(p =>
      `<option value="${esc(p.id)}" ${p.id === state.settings.imageProviderId ? 'selected' : ''}>${esc(p.name)}</option>`).join('');
    const fileRows = files.length ? files.map(file => `
      <div class="node-row">
        <div class="node-main">
          <strong dir="ltr">${esc(file.name)}</strong>
          <span class="hint" dir="ltr">${esc(file.folder)} · ${esc(file.size)} B</span>
        </div>
        <button class="btn small" data-file="${esc(file.path)}" data-name="${esc(file.name)}" type="button">${esc(s('download'))}</button>
      </div>`).join('') : emptyBox(s('noFiles'));
    return `
      <div class="grid two">
        <section class="card">
          <div class="card-head"><h2>${esc(s('docGen'))}</h2></div>
          <form id="docForm" class="stack">
            <div class="grid two">
              <div class="field"><label for="docKind">${esc(s('format'))}</label>
                <select id="docKind" name="kind">
                  <option value="docx">Word (.docx)</option>
                  <option value="xlsx">Excel (.xlsx)</option>
                  <option value="pptx">PowerPoint (.pptx)</option>
                  <option value="pdf">PDF</option>
                  <option value="html">${esc(s('visualization'))}</option>
                </select></div>
              <div class="field"><label for="docTitle">${esc(s('title'))}</label>
                <input id="docTitle" name="title" required></div>
            </div>
            <div class="field"><label>${esc(s('body'))}</label>
              <textarea name="body" rows="7" placeholder="${esc(s('docBodyHint'))}"></textarea></div>
            <div class="row"><button class="btn primary" type="submit">${esc(s('generate'))}</button></div>
          </form>
          <div id="docResult" class="hint"></div>
        </section>
        <section class="card">
          <div class="card-head"><h2>${esc(s('webSearch'))}</h2></div>
          <div class="row">
            <input id="webQuery" aria-label="${esc(s('webQueryHint'))}" placeholder="${esc(s('webQueryHint'))}" style="flex:1">
            <button class="btn" id="webSearchBtn" type="button">${esc(s('search'))}</button>
          </div>
          <div id="webResults" class="stack" style="margin-top:12px"></div>
        </section>
        <section class="card">
          <div class="card-head"><h2>${esc(s('imageGen'))}</h2></div>
          <div class="field"><label for="imagePrompt">${esc(s('prompt'))}</label><textarea id="imagePrompt" rows="3"></textarea></div>
          <div class="grid two">
            <div class="field"><label for="imageProvider">${esc(s('provider'))}</label>
              <select id="imageProvider"><option value="">${esc(s('none'))}</option>${providers}</select></div>
            <div class="field"><label for="imageModel">${esc(s('model'))}</label><input id="imageModel" value="${esc(state.settings.imageModel || '')}"></div>
          </div>
          <div class="row"><button class="btn" id="imageBtn" type="button">${esc(s('generate'))}</button></div>
          <div id="imageResult" class="hint"></div>
        </section>
        <section class="card">
          <div class="card-head"><h2>${esc(s('voice'))}</h2></div>
          <p class="hint">${esc(s('voiceHint'))}</p>
          <div class="field"><label for="voiceText">${esc(s('text'))}</label><textarea id="voiceText" rows="3"></textarea></div>
          <div class="row">
            <button class="btn" id="voiceSpeak" type="button">${esc(s('speak'))}</button>
            <button class="btn" id="voiceWav" type="button">${esc(s('saveWav'))}</button>
          </div>
          <p class="hint" dir="ltr">voices: ${esc((voice.voices || []).join(' · ') || '—')}<br>
            recognizers: ${esc((voice.recognizers || []).join(' · ') || '—')}</p>
        </section>
      </div>
      <section class="card">
        <div class="card-head"><h2>${esc(s('files'))}</h2></div>
        <div class="stack">${fileRows}</div>
      </section>`;
  }

  // ---------- page: search ----------
  async function pageSearch() {
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('globalSearch'))}</h2></div>
        <div class="row">
          <input id="searchInput" aria-label="${esc(s('search'))}" placeholder="${esc(s('searchHint'))}" style="flex:1">
          <button class="btn primary" id="searchBtn" type="button">${esc(s('search'))}</button>
        </div>
        <p class="hint">${esc(s('searchScope'))}</p>
      </section>
      <section class="card"><div id="searchResults" class="stack">${emptyBox(s('searchPrompt'))}</div></section>`;
  }

  async function runGlobalSearch() {
    const input = $('#searchInput');
    const box = $('#searchResults');
    if (!input || !box) return;
    const query = input.value.trim();
    if (!query) return;
    box.innerHTML = `<div class="empty">${esc(s('loading'))}</div>`;
    try {
      const data = await api('/admin/api/search?q=' + encodeURIComponent(query));
      const hits = data.hits || [];
      if (!hits.length) { box.innerHTML = emptyBox(s('noResults')); return; }
      box.innerHTML = hits.map((hit, index) => `
        <button class="node-row search-hit" data-hit="${index}" type="button">
          <div class="node-main">
            <strong>${esc(hit.title || '—')}</strong>
            <span class="badge">${esc(hit.source)}</span>
            <span class="hint">${esc(hit.snippet || '')}</span>
          </div>
        </button>`).join('');
      $$('[data-hit]').forEach(button => button.addEventListener('click', () => {
        openSearchHit(hits[Number(button.dataset.hit)]);
      }));
    } catch (err) {
      box.innerHTML = `<div class="notice bad">${esc(errorText(err))}</div>`;
    }
  }

  // ---------- settings: parity ----------
  function parityBadge(status) {
    const map = { done: ['ok', s('parityDone')], partial: ['warn', s('parityPartial')],
      needsKey: ['warn', s('parityNeedsKey')], impossible: ['bad', s('parityImpossible')] };
    const [cls, label] = map[status] || ['muted', status];
    return `<span class="badge ${cls}">${esc(label)}</span>`;
  }

  async function pageParity() {
    const data = await api('/admin/api/parity');
    const rows = data.rows || [];
    const summary = data.summary || {};
    const body = rows.map(row => `
      <tr>
        <td><strong>${esc(MR.lang === 'en' ? row.en : row.fa)}</strong></td>
        <td>${parityBadge(row.status)}</td>
        <td class="hint">${esc(MR.lang === 'en' ? row.reasonEn : row.reasonFa)}</td>
      </tr>`).join('');
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('parityTitle'))}</h2></div>
        <p class="hint">${esc(s('parityIntro'))}</p>
        <div class="grid four" style="margin-bottom:16px">
          <div class="card stat"><div class="eyebrow">${esc(s('parityDone'))}</div><div class="stat-value">${esc(summary.done || 0)}</div></div>
          <div class="card stat"><div class="eyebrow">${esc(s('parityPartial'))}</div><div class="stat-value">${esc(summary.partial || 0)}</div></div>
          <div class="card stat"><div class="eyebrow">${esc(s('parityNeedsKey'))}</div><div class="stat-value">${esc(summary.needsKey || 0)}</div></div>
          <div class="card stat"><div class="eyebrow">${esc(s('parityTotal'))}</div><div class="stat-value">${esc(summary.total || 0)}</div></div>
        </div>
        <table class="table"><thead><tr>
          <th>${esc(s('capability'))}</th><th>${esc(s('status'))}</th><th>${esc(s('detail'))}</th>
        </tr></thead><tbody>${body}</tbody></table>
      </section>`;
  }

  async function pageUsage() {
    const data = await api('/admin/api/usage?days=' + usageDays);
    const totals = data.totals || {};
    const rows = data.rows || [];
    const fmt = value => (value || 0).toLocaleString(MR.lang === 'en' ? 'en-GB' : 'fa-IR');
    const body = rows.length ? rows.map(row => `
      <tr>
        <td dir="ltr">${esc(row.provider || '—')}</td>
        <td dir="ltr">${esc(row.model || '—')}</td>
        <td dir="ltr">${fmt(row.prompt)}</td>
        <td dir="ltr">${fmt(row.completion)}</td>
        <td dir="ltr">${fmt(row.count)}</td>
      </tr>`).join('')
      : `<tr><td colspan="5">${emptyBox(s('usageEmpty'))}</td></tr>`;
    const options = [7, 30, 90, 365].map(days =>
      `<option value="${days}" ${days === usageDays ? 'selected' : ''}>${esc(s('usageDaysOption').replace('{n}', days))}</option>`).join('');
    return `
      <section class="card">
        <div class="card-head">
          <div><h2>${esc(s('usageTitle'))}</h2><p class="hint">${esc(s('usageIntro'))}</p></div>
          <select id="usageDays" class="mini" title="${esc(s('usageDays'))}">${options}</select>
        </div>
        <div class="grid four" style="margin-bottom:16px">
          <div class="card stat"><div class="eyebrow">${esc(s('usagePrompt'))}</div><div class="stat-value">${esc(fmt(totals.prompt))}</div></div>
          <div class="card stat"><div class="eyebrow">${esc(s('usageCompletion'))}</div><div class="stat-value">${esc(fmt(totals.completion))}</div></div>
          <div class="card stat"><div class="eyebrow">${esc(s('usageTotal'))}</div><div class="stat-value">${esc(fmt((totals.prompt || 0) + (totals.completion || 0)))}</div></div>
          <div class="card stat"><div class="eyebrow">${esc(s('usageRequests'))}</div><div class="stat-value">${esc(fmt(totals.requests))}</div></div>
        </div>
        <div class="table-wrap"><table><thead><tr>
          <th>${esc(s('usageProvider'))}</th><th>${esc(s('model'))}</th>
          <th>${esc(s('usagePrompt'))}</th><th>${esc(s('usageCompletion'))}</th><th>${esc(s('usageRequests'))}</th>
        </tr></thead><tbody>${body}</tbody></table></div>
      </section>`;
  }

  // ---------- settings: projects ----------
  async function pageProjects() {
    const data = await api('/admin/api/projects');
    projects = data.projects || [];
    const cards = projects.length ? projects.map(project => `
      <div class="card">
        <div class="card-head">
          <div><h3>${esc(project.name)}</h3>
            <p class="hint" dir="ltr">${esc(project.workspacePath || '—')}</p></div>
          <div class="row">
            <button class="btn small" data-project-context="${esc(project.id)}" type="button">context.md</button>
            <button class="btn small" data-project-agents="${esc(project.id)}" type="button">AGENTS.md</button>
            <button class="btn small" data-project-edit="${esc(project.id)}" type="button">${esc(s('edit'))}</button>
            <button class="btn small" data-project-del="${esc(project.id)}" type="button">${esc(s('delete'))}</button>
          </div>
        </div>
        <dl class="kv">
          <dt>${esc(s('model'))}</dt><dd dir="ltr">${esc(project.model || '—')}</dd>
          <dt>${esc(s('memory'))}</dt><dd dir="ltr">${esc(project.contextLength || 0)}</dd>
          <dt>AGENTS.md</dt><dd>${project.hasAgentsMd ? '✓' : '—'}</dd>
        </dl>
      </div>`).join('') : emptyBox(s('noProjects'));
    return `
      <section class="card">
        <div class="card-head">
          <div><h2>${esc(s('tabProjects'))}</h2><p class="hint">${esc(s('projectsHint'))}</p></div>
          <button class="btn primary" id="addProject" type="button">${esc(s('add'))}</button>
        </div>
      </section>
      <div class="stack">${cards}</div>`;
  }

  // ---------- settings: memory ----------
  async function pageMemory() {
    const data = await api('/admin/api/memory');
    const entries = data.entries || [];
    const rows = entries.length ? entries.map(entry => `
      <div class="node-row">
        <div class="node-main"><strong>${esc(entry.text)}</strong>
          <span class="hint">${esc(fmtTime(new Date(entry.createdAt).getTime() / 1000))}</span></div>
        <button class="btn small" data-memory-del="${esc(entry.id)}" type="button">${esc(s('delete'))}</button>
      </div>`).join('') : emptyBox(s('noMemory'));
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabMemory'))}</h2></div>
        <p class="hint">${esc(s('memoryHint'))}</p>
        <form id="memoryForm" class="row">
          <input name="text" aria-label="${esc(s('memoryPlaceholder'))}" placeholder="${esc(s('memoryPlaceholder'))}" style="flex:1" required>
          <button class="btn primary" type="submit">${esc(s('add'))}</button>
        </form>
      </section>
      <section class="card"><div class="stack">${rows}</div></section>
      `;
  }

  // ---------- settings: skills ----------
  async function pageSkills() {
    const data = await api('/admin/api/skills');
    skills = data.skills || [];
    const rows = skills.length ? skills.map(skill => `
      <div class="node-row">
        <div class="node-main">
          <strong>${esc(skill.name)}</strong>
          <span class="badge ${skill.enabled ? 'ok' : 'muted'}">${skill.enabled ? s('enabled') : s('disabled')}</span>
          <span class="hint">${esc(skill.description || '')}</span>
        </div>
        <div class="row">
          <button class="btn small" data-skill-edit="${esc(skill.id)}" type="button">${esc(s('edit'))}</button>
          <button class="btn small" data-skill-del="${esc(skill.id)}" type="button">${esc(s('delete'))}</button>
        </div>
      </div>`).join('') : emptyBox(s('noSkills'));
    return `
      <section class="card">
        <div class="card-head">
          <div><h2>${esc(s('tabSkills'))}</h2><p class="hint">${esc(s('skillsHint'))}</p></div>
          <button class="btn primary" id="addSkill" type="button">${esc(s('add'))}</button>
        </div>
      </section>
      <section class="card"><div class="stack">${rows}</div></section>
      <section class="card">
        <div class="card-head">
          <div><h2>${esc(s('marketplace'))}</h2><p class="hint">${esc(s('marketplaceHint'))}</p></div>
          <button class="btn ghost small" id="marketLoad" type="button">${esc(s('marketLoad'))}</button>
        </div>
        <div class="field"><label for="marketUrl">${esc(s('marketplaceUrl'))}</label>
          <input id="marketUrl" dir="ltr" value="${esc((state.settings || {}).marketplaceUrl || '')}"></div>
        <div class="field"><label for="marketKey">${esc(s('marketplaceKey'))}</label>
          <input id="marketKey" dir="ltr" value="${esc((state.settings || {}).marketplacePublicKey || '')}">
          <p class="hint">${esc(s('marketplaceKeyHint'))}</p></div>
        <div class="stack" id="marketList"></div>
      </section>`;
  }

  // ---------- settings: templates ----------
  async function pageTemplates() {
    const data = await api('/admin/api/templates');
    const items = data.templates || [];
    const rows = items.length ? items.map(template => `
      <div class="node-row">
        <div class="node-main"><strong>${esc(template.name)}</strong>
          <span class="badge">${esc(template.kind)}</span>
          <span class="hint" dir="ltr">${esc(template.fileName)} · ${esc(template.size)} B</span></div>
        <div class="row">
          <button class="btn small" data-template-use="${esc(template.id)}" type="button">${esc(s('use'))}</button>
          <button class="btn small" data-template-del="${esc(template.id)}" type="button">${esc(s('delete'))}</button>
        </div>
      </div>`).join('') : emptyBox(s('noTemplates'));
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabTemplates'))}</h2></div>
        <p class="hint">${esc(s('templatesHint'))}</p>
        <form id="templateForm" class="stack">
          <div class="grid two">
            <div class="field"><label>${esc(s('name'))}</label><input name="name" required></div>
            <div class="field"><label>${esc(s('sourcePath'))}</label><input name="sourcePath" dir="ltr" required></div>
          </div>
          <div class="row"><button class="btn primary" type="submit">${esc(s('add'))}</button></div>
        </form>
      </section>
      <section class="card"><div class="stack">${rows}</div></section>`;
  }

  // ---------- settings: schedules ----------
  async function pageSchedules() {
    const data = await api('/admin/api/schedules');
    const items = data.schedules || [];
    const rows = items.length ? items.map(item => `
      <div class="node-row">
        <div class="node-main">
          <strong>${esc(item.title)}</strong>
          <span class="badge ${item.lastStatus === 'failed' ? 'bad' : (item.lastStatus === 'ok' ? 'ok' : 'muted')}">${esc(item.lastStatus || '—')}</span>
          <span class="hint">${esc(s('every'))} ${esc(item.intervalMinutes)} ${esc(s('minutes'))} · ${esc(s('next'))} ${esc(fmtTime(new Date(item.nextRunAt).getTime() / 1000))}</span>
          ${item.missedRuns ? `<span class="badge warn">${esc(s('missed'))}: ${esc(item.missedRuns)}</span>` : ''}
        </div>
        <div class="row">
          <button class="btn small" data-schedule-run="${esc(item.id)}" type="button">${esc(s('runNow'))}</button>
          <button class="btn small" data-schedule-del="${esc(item.id)}" type="button">${esc(s('delete'))}</button>
        </div>
      </div>`).join('') : emptyBox(s('noSchedules'));
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabSchedules'))}</h2></div>
        <p class="hint">${esc(s('schedulesHint'))}</p>
        <form id="scheduleForm" class="stack">
          <div class="grid two">
            <div class="field"><label>${esc(s('title'))}</label><input name="title" required></div>
            <div class="field"><label>${esc(s('model'))}</label><input name="model" dir="ltr"></div>
          </div>
          <div class="field"><label>${esc(s('prompt'))}</label><textarea name="prompt" rows="3" required></textarea></div>
          <div class="field"><label>${esc(s('intervalMinutes'))}</label><input name="intervalMinutes" type="number" min="1" value="60"></div>
          <div class="row"><button class="btn primary" type="submit">${esc(s('add'))}</button></div>
        </form>
      </section>
      <section class="card"><div class="stack">${rows}</div></section>`;
  }

  // ---------- settings: connectors ----------
  async function pageConnectors() {
    const data = await api('/admin/api/connectors');
    const items = data.connectors || [];
    const rows = items.length ? items.map(item => `
      <div class="node-row">
        <div class="node-main"><strong>${esc(item.name)}</strong>
          <span class="badge">${esc(item.method)}</span>
          <span class="hint" dir="ltr">${esc(item.baseUrl)}</span></div>
        <div class="row">
          <button class="btn small" data-connector-call="${esc(item.id)}" type="button">${esc(s('call'))}</button>
          <button class="btn small" data-connector-del="${esc(item.id)}" type="button">${esc(s('delete'))}</button>
        </div>
      </div>`).join('') : emptyBox(s('noConnectors'));
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabConnectors'))}</h2></div>
        <p class="hint">${esc(s('connectorsHint'))}</p>
        <form id="connectorForm" class="stack">
          <div class="grid two">
            <div class="field"><label>${esc(s('name'))}</label><input name="name" required></div>
            <div class="field"><label>${esc(s('method'))}</label>
              <select name="method"><option>GET</option><option>POST</option></select></div>
          </div>
          <div class="field"><label>URL</label><input name="baseUrl" dir="ltr" required></div>
          <div class="field"><label>${esc(s('headers'))}</label><textarea name="headersJson" rows="2" dir="ltr">{}</textarea></div>
          <div class="row"><button class="btn primary" type="submit">${esc(s('add'))}</button></div>
        </form>
      </section>
      <section class="card"><div class="stack">${rows}</div></section>`;
  }

  // ---------- settings: google accounts ----------
  async function pageGoogleAccounts() {
    const data = await api('/admin/api/google/accounts');
    const items = data.accounts || [];
    const configured = !!data.clientIdConfigured;
    const rows = items.length ? items.map(item => `
      <div class="node-row">
        <div class="node-main">
          <strong>${esc(item.name || item.email)}</strong>
          <span class="hint" dir="ltr">${esc(item.email)}</span>
          ${item.active ? `<span class="badge">${esc(s('googleActive'))}</span>` : ''}
        </div>
        <div class="row">
          ${item.active ? '' : `<button class="btn small" data-google-switch="${esc(item.id)}" type="button">${esc(s('googleSwitch'))}</button>`}
          <button class="btn small" data-google-del="${esc(item.id)}" type="button">${esc(s('delete'))}</button>
        </div>
      </div>`).join('') : emptyBox(s('googleNoAccounts'));
    return `
      <section class="card">
        <div class="card-head">
          <h2>${esc(s('tabGoogle'))}</h2>
          <span class="badge">${esc(configured ? s('googleConfigured') : s('googleNotConfigured'))}</span>
        </div>
        <p class="hint">${esc(s('googleAccountsHint'))}</p>
        <form id="googleConfigForm" class="stack">
          <div class="grid two">
            <div class="field">
              <label>${esc(s('googleClientId'))}</label>
              <input name="clientId" dir="ltr" placeholder="xxxx.apps.googleusercontent.com" required>
            </div>
            <div class="field">
              <label>${esc(s('googleClientSecret'))}</label>
              <input name="clientSecret" type="password" dir="ltr" autocomplete="off">
            </div>
          </div>
          <div class="row">
            <button class="btn small" type="submit">${esc(s('save'))}</button>
            <button class="btn primary" id="googleLoginBtn" type="button" ${configured ? '' : 'disabled'}>${esc(s('googleLogin'))}</button>
          </div>
        </form>
        ${configured ? '' : `<p class="hint">${esc(s('googleConfigMissing'))}</p>`}
      </section>
      <section class="card"><div class="stack">${rows}</div></section>`;
  }

  // ---------- settings: mcp ----------
  async function pageMcp() {
    const data = await api('/admin/api/mcp');
    const items = data.servers || [];
    const rows = items.length ? items.map(item => `
      <div class="node-row">
        <div class="node-main"><strong>${esc(item.name)}</strong>
          ${item.transport === 'http' && item.authorized
            ? `<span class="badge ok">${esc(s('mcpAuthorized'))}</span>` : ''}
          <span class="hint" dir="ltr">${esc(item.transport === 'http'
            ? item.url
            : (item.command + ' ' + (item.arguments || '')))}</span></div>
        <div class="row">
          <button class="btn small" data-mcp-test="${esc(item.id)}" type="button">${esc(s('test'))}</button>
          <button class="btn small" data-mcp-del="${esc(item.id)}" type="button">${esc(s('delete'))}</button>
        </div>
      </div>`).join('') : emptyBox(s('noMcp'));
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabMcp'))}</h2>
          <button class="btn ghost small" id="mcpRefresh" type="button">${esc(s('mcpRefresh'))}</button></div>
        <p class="hint">${esc(s('mcpHint'))}</p>
        <p class="hint">${esc(s('mcpOAuthHint'))}</p>
        <form id="mcpForm" class="stack">
          <div class="grid two">
            <div class="field"><label>${esc(s('name'))}</label><input name="name" required></div>
            <div class="field"><label>${esc(s('transport'))}</label>
              <select name="transport">
                <option value="stdio">${esc(s('mcpStdio'))}</option>
                <option value="http">${esc(s('mcpHttp'))}</option>
              </select></div>
          </div>
          <div class="field"><label>${esc(s('mcpUrl'))}</label><input name="url" dir="ltr" placeholder="https://host/mcp">
            <p class="hint">${esc(s('mcpUrlHint'))}</p></div>
          <div class="field"><label>${esc(s('command'))}</label><input name="command" dir="ltr"></div>
          <div class="field"><label>${esc(s('arguments'))}</label><input name="arguments" dir="ltr"></div>
          <div class="field"><label>${esc(s('workingDirectory'))}</label><input name="workingDirectory" dir="ltr"></div>
          <div class="row"><button class="btn primary" type="submit">${esc(s('add'))}</button></div>
        </form>
      </section>
      <section class="card"><div class="stack">${rows}</div></section>`;
  }

  // ---------- settings: browser ----------
  async function pageBrowser() {
    let detect = { browsers: [], selected: 'auto', customPath: '', port: 9222 };
    let error = '';
    try { detect = await api('/admin/api/browser/detect'); } catch (err) { error = errorText(err); }
    const installed = detect.browsers || [];
    const selected = detect.selected || 'auto';
    const options = [`<option value="auto" ${selected === 'auto' ? 'selected' : ''}>${esc(s('browserAuto'))}</option>`]
      .concat(installed.map(b => {
        const label = b.supportsCdp ? b.name : `${b.name} — ${s('firefoxNotCdp')}`;
        return `<option value="${esc(b.kind)}" ${selected === b.kind ? 'selected' : ''} ${b.supportsCdp ? '' : 'disabled'}>${esc(label)}</option>`;
      }))
      .concat([`<option value="custom" ${selected === 'custom' ? 'selected' : ''}>${esc(s('browserCustom'))}</option>`]);
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabBrowser'))}</h2></div>
        <p class="hint">${esc(s('browserHint'))}</p>
        <div class="row" style="margin-bottom:10px">
          <span class="hint">${esc(s('attachedBrowser'))}:</span>
          <span id="browserStatusChip" class="hint">${esc(s('loading'))}</span>
          <span class="hint" dir="ltr">:${esc(String(detect.port || 9222))}</span>
        </div>
        <form id="browserForm" class="stack">
          <div class="grid two">
            <div class="field"><label>${esc(s('browserKind'))}</label>
              <select name="browserKind">${options.join('')}</select></div>
            <div class="field"><label>${esc(s('browserPort'))}</label>
              <input name="browserPort" type="number" dir="ltr" value="${esc(String(detect.port || 9222))}"></div>
          </div>
          <div class="field"><label>${esc(s('browserPath'))}</label>
            <input name="browserPath" dir="ltr" value="${esc(detect.customPath || '')}" placeholder="C:\\...\\chrome.exe"></div>
          <div class="row">
            <button class="btn" type="submit">${esc(s('saveBrowser'))}</button>
            <button class="btn" id="browserDetect" type="button">${esc(s('detectBrowsers'))}</button>
          </div>
          ${installed.length ? '' : `<p class="hint">${esc(s('noBrowserInstalled'))}</p>`}
        </form>
      </section>
      <section class="card">
        <div class="card-head"><h2>${esc(s('launchChrome'))}</h2></div>
        <div class="row">
          <input id="browserUrl" dir="ltr" aria-label="${esc(s('browserUrl'))}" placeholder="https://" style="flex:1">
          <button class="btn" id="browserLaunch" type="button">${esc(s('launchChrome'))}</button>
          <button class="btn primary" id="browserGo" type="button">${esc(s('open'))}</button>
        </div>
        <div class="row" style="margin-top:10px">
          <input id="browserSelector" dir="ltr" aria-label="${esc(s('browserSelector'))}" placeholder="CSS selector" style="flex:1">
          <input id="browserText" aria-label="${esc(s('text'))}" placeholder="${esc(s('text'))}" style="flex:1">
          <button class="btn" id="browserClick" type="button">${esc(s('click'))}</button>
          <button class="btn" id="browserType" type="button">${esc(s('type'))}</button>
        </div>
      </section>
      <section class="card"><div class="stack" id="browserTabs">${emptyBox(error || s('noTabs'))}</div></section>`;
  }

  async function loadBrowserStatus() {
    const chip = $('#browserStatusChip');
    const box = $('#browserTabs');
    if (!chip || !box) return;
    let status = { running: false, browser: '' };
    try { status = await api('/admin/api/browser/status'); } catch { /* best effort */ }
    chip.className = status.running ? 'ok' : 'bad';
    chip.textContent = status.running
      ? s('browserRunning') + (status.browser ? ' — ' + status.browser : '')
      : s('browserNotRunning');
    if (!status.running) {
      box.innerHTML = emptyBox(s('noTabs'));
      return;
    }
    try {
      const tabs = (await api('/admin/api/browser/tabs')).tabs || [];
      box.innerHTML = tabs.length ? tabs.map(tab => `
        <div class="node-row">
          <div class="node-main"><strong>${esc(tab.title || '—')}</strong>
            <span class="hint" dir="ltr">${esc(tab.url)}</span></div>
          <button class="btn small" data-tab-read="${esc(tab.id)}" type="button">${esc(s('readPage'))}</button>
        </div>`).join('') : emptyBox(s('noTabs'));
      $$('[data-tab-read]').forEach(button => button.addEventListener('click', async () => {
        try {
          const data = await api('/admin/api/browser/action', { method: 'POST',
            body: { action: 'text', tabId: button.dataset.tabRead } });
          openModal(s('readPage'), `<pre class="mono" style="white-space:pre-wrap">${esc(data.text || '')}</pre>`);
        } catch (err) { toast(errorText(err), true); }
      }));
    } catch (err) {
      box.innerHTML = `<div class="notice bad">${esc(errorText(err))}</div>`;
    }
  }

  // ---------- page: overview ----------
  // ---------- page: chat ----------
  async function loadChat() {
    const [list, models] = await Promise.all([
      api('/admin/api/chat/conversations'),
      api('/admin/api/chat/models')
    ]);
    chat.conversations = list.conversations || [];
    chat.models = models.models || [];
    if (chat.activeId && !chat.conversations.some(c => c.id === chat.activeId)) chat.activeId = '';
    if (!chat.activeId && chat.conversations.length) chat.activeId = chat.conversations[0].id;
    if (chat.activeId) {
      const data = await api('/admin/api/chat/conversations/' +
        encodeURIComponent(chat.activeId) + '/messages');
      chat.messages = data.messages || [];
      if (!chat.model) chat.model = data.conversation.model || 'auto';
    } else {
      chat.messages = [];
      if (!chat.model) chat.model = 'auto';
    }
    if (chat.model !== 'auto' && !chat.models.some(m => m.id === chat.model)) {
      chat.model = 'auto';
    }
  }

  function chatListHtml() {
    if (!chat.conversations.length) return emptyBox(s('newChat'));
    return chat.conversations.map(item => `
      <div class="chat-item ${item.id === chat.activeId ? 'active' : ''}">
        <button class="chat-open" data-chat-open="${esc(item.id)}" type="button">
          <strong>${esc(item.title || s('newChat'))}</strong>
          <small dir="ltr">${esc(item.model === 'auto' ? s('modelAuto') : (item.model || ''))}</small>
        </button>
        <button class="icon-btn" data-chat-del="${esc(item.id)}" type="button"
          title="${esc(s('delete'))}">×</button>
      </div>`).join('');
  }

  function toolStepsHtml(metaRaw) {
    if (!metaRaw || typeof metaRaw !== 'string') return '';
    let tools = null;
    try {
      const meta = JSON.parse(metaRaw);
      tools = Array.isArray(meta?.tools) ? meta.tools : null;
    } catch { return ''; }
    if (!tools || !tools.length) return '';
    return `<div class="chat-tools">${tools.map(step => {
      const ok = Boolean(step?.ok);
      const preview = String(step?.preview || '');
      return `<div class="chat-tool ${ok ? 'ok' : 'bad'}" data-tool="${esc(step?.tool || '')}">` +
        `<span class="chat-tool-name mono" dir="ltr">${esc(step?.tool || '')}</span>` +
        `<span class="chat-tool-detail mono" dir="ltr">${esc(step?.detail || '')}</span>` +
        `<span class="chat-tool-state">${esc(ok ? s('toolOk') : s('toolFailed'))}</span>` +
        (preview ? `<div class="chat-tool-out mono" dir="ltr">${esc(preview)}</div>` : '') +
      `</div>`;
    }).join('')}</div>`;
  }

  function messageHtml(message) {
    const mine = message.role === 'user';
    const toolsHtml = mine ? '' : toolStepsHtml(message.meta);
    return `<div class="chat-msg ${mine ? 'mine' : 'theirs'}" data-msg-id="${esc(message.id || '')}">
      <div class="chat-avatar" aria-hidden="true">${avatarHtml(mine)}</div>
      <div class="chat-body">
        <div class="chat-role">${esc(mine ? s('you') : s('assistant'))}</div>
        ${toolsHtml}
        <div class="chat-text">${esc(message.content)}</div>
        <div class="chat-actions">
          <button class="msg-act" data-msg-copy type="button"
            title="${esc(s('copyMessage'))}">⧉</button>
          <button class="msg-act" data-msg-edit type="button"
            title="${esc(s('editMessage'))}">✎</button>
          ${mine ? '' : `<button class="msg-act" data-msg-regen type="button"
            title="${esc(s('regenerate'))}">↻</button>`}
          <button class="msg-act danger" data-msg-del type="button"
            title="${esc(s('deleteMessage'))}">🗑</button>
        </div>
      </div>
    </div>`;
  }

  function avatarHtml(mine) {
    if (!mine) return '<img src="/assets/MinuAI-symbol.png" alt="">';
    return '<svg viewBox="0 0 24 24" width="15" height="15" fill="currentColor" aria-hidden="true">'
      + '<path d="M12 12a5 5 0 1 0 0-10 5 5 0 0 0 0 10Zm0 2c-4.4 0-8 2.2-8 5v1h16v-1c0-2.8-3.6-5-8-5Z"/></svg>';
  }

  function streamingHtml() {
    return `<div class="chat-msg theirs streaming" id="chatStreaming">
      <div class="chat-avatar" aria-hidden="true">${avatarHtml(false)}</div>
      <div class="chat-body">
        <div class="chat-role">${esc(s('assistant'))}</div>
        <div class="chat-tools" id="chatTools"></div>
        <div class="chat-text"></div>
      </div>
    </div>`;
  }

  function appendToolStep(event) {
    const box = $('#chatTools');
    if (!box) return;
    const step = document.createElement('div');
    step.className = 'chat-tool';
    step.dataset.tool = event.tool || '';
    step.innerHTML = `<span class="chat-tool-name mono" dir="ltr">${esc(event.tool || '')}</span>
      <span class="chat-tool-detail mono" dir="ltr">${esc(event.detail || '')}</span>
      <span class="chat-tool-state">${esc(s('toolRunning'))}</span>`;
    box.appendChild(step);
    const messages = $('#chatMessages');
    if (messages) messages.scrollTop = messages.scrollHeight;
  }

  function resolveToolStep(event) {
    const box = $('#chatTools');
    const steps = box ? box.querySelectorAll('.chat-tool') : [];
    const step = steps[steps.length - 1];
    if (!step) return;
    step.classList.add(event.ok ? 'ok' : 'bad');
    const state = step.querySelector('.chat-tool-state');
    if (state) state.textContent = event.ok ? s('toolOk') : s('toolFailed');
    const preview = (event.text || '').split('\n').slice(0, 2).join(' · ');
    if (preview) {
      const line = document.createElement('div');
      line.className = 'chat-tool-out mono';
      line.dir = 'ltr';
      line.textContent = preview.slice(0, 160);
      step.appendChild(line);
    }
  }

  function insertIntoComposer(text) {
    const input = $('#chatInput');
    if (!input) return;
    const start = typeof input.selectionStart === 'number'
      ? input.selectionStart : input.value.length;
    const end = typeof input.selectionEnd === 'number'
      ? input.selectionEnd : input.value.length;
    const before = input.value.slice(0, start);
    const after = input.value.slice(end);
    const glue = before.length && !before.endsWith('\n') ? '\n' : '';
    input.value = before + glue + text + after;
    input.focus();
    const caret = (before + glue + text).length;
    input.setSelectionRange(caret, caret);
  }

  function bindMessageActions() {
    const bind = (selector, handler) => $$(selector).forEach(button => {
      if (button.dataset.bound) return;
      button.dataset.bound = '1';
      button.addEventListener('click', () => handler(button));
    });
    const rowOf = button => button.closest('.chat-msg');
    const textOf = button => rowOf(button)?.querySelector('.chat-text')?.textContent || '';
    bind('[data-msg-copy]', button => copy(textOf(button)));
    bind('[data-msg-edit]', button => startInlineEdit(button));
    bind('[data-msg-del]', button => deleteMessage(rowOf(button)?.dataset.msgId || ''));
    bind('[data-msg-regen]', button => regenerateMessage(rowOf(button)?.dataset.msgId || ''));
  }

  // Edits a message in place (like ChatGPT/Claude) instead of copying it to the composer.
  function startInlineEdit(button) {
    const row = button.closest('.chat-msg');
    const body = row?.querySelector('.chat-body');
    const textEl = body?.querySelector('.chat-text');
    const messageId = row?.dataset.msgId || '';
    if (!row || !body || !textEl || !messageId || body.querySelector('.msg-editor')) return;

    const original = textEl.textContent;
    const mine = row.classList.contains('mine');
    const editor = document.createElement('div');
    editor.className = 'msg-editor';
    const area = document.createElement('textarea');
    area.className = 'msg-edit-input';
    area.value = original;
    area.dir = 'auto';
    const bar = document.createElement('div');
    bar.className = 'msg-edit-bar';
    const saveButton = document.createElement('button');
    saveButton.type = 'button';
    saveButton.className = 'btn small';
    saveButton.textContent = s('save');
    const cancelButton = document.createElement('button');
    cancelButton.type = 'button';
    cancelButton.className = 'btn ghost small';
    cancelButton.textContent = s('cancel');
    bar.append(saveButton, cancelButton);
    editor.append(area, bar);
    textEl.replaceWith(editor);
    const actions = row.querySelector('.chat-actions');
    if (actions) actions.hidden = true;

    const grow = () => {
      area.style.height = 'auto';
      area.style.height = Math.min(area.scrollHeight, 340) + 'px';
    };
    area.addEventListener('input', grow);
    grow();
    area.focus();
    area.setSelectionRange(area.value.length, area.value.length);

    const close = () => {
      editor.replaceWith(textEl);
      if (actions) actions.hidden = false;
    };
    cancelButton.addEventListener('click', close);
    area.addEventListener('keydown', event => {
      if (event.key === 'Escape') { event.preventDefault(); close(); }
      else if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
        // Enter saves the edit and continues the conversation from this
        // user message; Shift+Enter keeps a line break, Ctrl+Enter only saves.
        event.preventDefault();
        commit(mine && !event.ctrlKey && !event.metaKey);
      }
    });

    const commit = async (continueAfter) => {
      const content = area.value.trim();
      if (!content) { area.focus(); return; }
      if (content === original && !continueAfter) { close(); return; }
      saveButton.disabled = true;
      try {
        const item = chat.messages.find(message => message.id === messageId);
        if (content !== original) {
          await api('/admin/api/chat/conversations/' + encodeURIComponent(chat.activeId) +
            '/messages/' + encodeURIComponent(messageId), { method: 'PATCH', body: { content } });
          if (item) item.content = content;
        }
        textEl.textContent = content;
        close();
        if (!continueAfter) { toast(s('saved')); return; }

        const box = $('#chatMessages');
        if (box) {
          let dropping = false;
          [...box.children].forEach(child => {
            if (child === row) { dropping = true; return; }
            if (dropping) child.remove();
          });
          box.insertAdjacentHTML('beforeend', streamingHtml());
          bindMessageActions();
          box.scrollTop = box.scrollHeight;
        }
        await runStream({
          conversationId: chat.activeId,
          model: chat.model,
          text: mine ? content : '',
          ...(mine ? { editMessageId: messageId } : { regenerateFrom: messageId }),
          projectId: chat.projectId,
          skillIds: chat.skillIds,
          reasoningEffort: chat.effort,
          attachmentIds: []
        });
      } catch (err) {
        saveButton.disabled = false;
        toast(errorText(err), true);
      }
    };
    saveButton.addEventListener('click', () => commit(false));
  }

  async function refreshMessages(silent = false) {
    if (!chat.activeId) { await route(); return; }
    try {
      const data = await api('/admin/api/chat/conversations/' +
        encodeURIComponent(chat.activeId) + '/messages');
      chat.messages = data.messages || [];
      const box = $('#chatMessages');
      if (box) {
        box.innerHTML = chat.messages.map(messageHtml).join('');
        box.scrollTop = box.scrollHeight;
        bindMessageActions();
      }
      if (!silent) toast(s('refreshed'));
    } catch (err) {
      toast(errorText(err), true);
    }
  }

  async function copyConversation() {
    if (!chat.messages.length) { toast(s('emptyChat'), true); return; }
    const text = chat.messages
      .map(message => (message.role === 'user' ? s('you') : s('assistant')) +
        ':\n' + message.content)
      .join('\n\n');
    await copy(text);
  }

  async function copyAttachmentText(id, name) {
    try {
      const data = await api('/admin/api/attachments/' + encodeURIComponent(id) + '/text');
      if (!data.text) { await copy(name); toast(s('noAttachmentText')); return; }
      await copy(data.text);
      toast(s('attachmentCopied'));
    } catch {
      await copy(name);
    }
  }

  async function pasteIntoComposer() {
    try {
      if (navigator.clipboard && navigator.clipboard.read) {
        const items = await navigator.clipboard.read();
        const files = [];
        for (const item of items) {
          for (const type of item.types || []) {
            if (!type.startsWith('image/')) continue;
            const blob = await item.getType(type);
            const ext = (type.split('/')[1] || 'png').replace('jpeg', 'jpg');
            files.push(new File([blob], 'clipboard-' + Date.now() + '.' + ext, { type }));
          }
        }
        if (files.length) { await uploadFiles(files); return; }
      }
      const text = await navigator.clipboard.readText();
      if (!text) { toast(s('pasteEmpty'), true); return; }
      insertIntoComposer(text);
    } catch {
      toast(s('pasteDenied'), true);
    }
  }

  // Local speech-to-text: the browser records nothing, the desktop process
  // asks the installed Windows recognizer for the first spoken phrase.
  async function listenIntoComposer(button) {
    if (button?.dataset.busy === '1') return;
    if (button) {
      button.dataset.busy = '1';
      button.classList.add('recording');
    }
    toast(s('listening'));
    try {
      const data = await api('/admin/api/voice/listen', { method: 'POST', body: { seconds: 15 } });
      if (data.ok && data.text) {
        insertIntoComposer(data.text);
        toast(s('voiceHeard').replace('{c}', Math.round((data.confidence || 0) * 100)));
      } else {
        const key = data.error === 'no_recognizer' ? 'voiceNoRecognizer'
          : data.error === 'no_audio_device' ? 'voiceNoMic'
          : 'voiceNoSpeech';
        toast(s(key), true);
      }
    } catch (err) {
      toast(errorText(err), true);
    } finally {
      if (button) {
        button.dataset.busy = '';
        button.classList.remove('recording');
      }
    }
  }

  async function pageChat() {
    // All four requests run together; the page no longer waits for them in series.
    await Promise.all([
      loadChat(),
      projects.length ? null : api('/admin/api/projects')
        .then(data => { projects = data.projects || []; }).catch(() => { projects = []; }),
      skills.length ? null : api('/admin/api/skills')
        .then(data => { skills = data.skills || []; }).catch(() => { skills = []; })
    ]);
    const autoSelected = !chat.model || chat.model === 'auto';
    const options = `<option value="auto" ${autoSelected ? 'selected' : ''}>${esc(s('modelAuto'))}</option>` +
      chat.models.map(m =>
        `<option value="${esc(m.id)}" ${m.id === chat.model ? 'selected' : ''}>${esc(m.display || m.id)}${m.free ? ' · ' + s('free') : ''}</option>`).join('');
    const projectOptions = projects.map(p =>
      `<option value="${esc(p.id)}" ${p.id === chat.projectId ? 'selected' : ''}>${esc(p.name)}</option>`).join('');
    const skillOptions = skills.filter(sk => sk.enabled).map(sk =>
      `<option value="${esc(sk.id)}" ${chat.skillIds.includes(sk.id) ? 'selected' : ''}>${esc(sk.name)}</option>`).join('');
    const effortOptions = ['', 'low', 'medium', 'high'].map(e =>
      `<option value="${e}" ${e === chat.effort ? 'selected' : ''}>${esc(e || s('effortAuto'))}</option>`).join('');
    const welcome = chat.messages.length ? '' : `
      <div class="chat-welcome">
        <img src="/assets/MinuAI-symbol.png" alt="" width="72" height="72">
        <h2>${esc(s('welcomeTitle'))}</h2>
        <p class="hint">${esc(s('welcomeText'))}</p>
      </div>`;
    const messages = chat.messages.map(messageHtml).join('');
    const disabled = chat.models.length ? '' : 'disabled';
    // Coming back to the chat while a reply is still streaming shows the
    // placeholder again and keeps the transcript in sync until it finishes.
    const streaming = chat.busy ? streamingHtml() : '';
    const attachments = chat.attachments.map(a => `
      <span class="chip" data-att="${esc(a.id)}">${esc(a.name)} · ${esc(a.kind)}
        <button class="chip-x chip-copy" data-att-copy="${esc(a.id)}" type="button"
          title="${esc(s('copyAttachment'))}">⧉</button>
        <button class="chip-x" data-att-del="${esc(a.id)}" type="button">×</button></span>`).join('');
    const active = chat.conversations.find(c => c.id === chat.activeId);
    return `
    <section class="chat-main">
      <div class="chat-head">
        <div class="chat-title">
          <h2>${esc(active ? active.title : s('chat'))}</h2>
          <span class="hint" id="chatMeta"></span>
        </div>
        <div class="chat-head-actions">
          <button class="icon-btn" id="chatRefresh" type="button"
            title="${esc(s('refreshMessages'))}">↻</button>
          <button class="icon-btn" id="chatChanges" type="button"
            title="${esc(s('chatChanges'))}">Δ</button>
          <button class="icon-btn" id="chatCopyAll" type="button"
            title="${esc(s('copyChat'))}">⧉</button>
          <button class="icon-btn" id="exportMd" type="button" title="Markdown">MD</button>
          <button class="icon-btn" id="exportHtml" type="button" title="HTML">HTML</button>
          <button class="icon-btn" id="exportPdf" type="button" title="PDF">PDF</button>
        </div>
      </div>
      <div class="chat-messages" id="chatMessages">${welcome}${messages}${streaming}</div>
      <div class="chat-dock">
        <div class="chips" id="chatAttachments">${attachments}</div>
        <div class="slash-menu" id="slashMenu" hidden></div>
        <form class="chat-composer" id="chatForm">
          <textarea id="chatInput" rows="1" aria-label="${esc(s('writeMessage'))}" placeholder="${esc(s('writeMessage'))}" ${disabled}></textarea>
          <div class="composer-bar">
            <div class="composer-tools">
              <label class="composer-icon" for="chatAttach" title="${esc(s('attach'))}">📎</label>
              <input id="chatAttach" type="file" hidden multiple>
              <button class="composer-icon" id="chatPaste" type="button"
                title="${esc(s('paste'))}">📋</button>
              <button class="composer-icon" id="chatMic" type="button"
                title="${esc(s('voiceInput'))}" aria-label="${esc(s('voiceInput'))}">🎙</button>
              <select id="chatModel" class="mini" aria-label="${esc(s('model'))}" title="${esc(s('model'))}" ${disabled}>${options ||
                `<option value="">${esc(s('addProviderFirst'))}</option>`}</select>
              <select id="chatEffort" class="mini" aria-label="${esc(s('effort'))}" title="${esc(s('effort'))}">${effortOptions}</select>
              <select id="chatProject" class="mini" aria-label="${esc(s('project'))}" title="${esc(s('project'))}">
                <option value="">${esc(s('noProject'))}</option>${projectOptions}
              </select>
              <select id="chatSkills" class="mini" multiple size="1"
                aria-label="${esc(s('skills'))}" title="${esc(s('skillsHint'))}">${skillOptions}</select>
            </div>
            <div class="composer-actions">
              <button class="btn ghost small" id="chatStop" type="button" hidden>${esc(s('stop'))}</button>
              <button class="composer-send" id="chatSend" type="submit"
                title="${esc(s('send'))}" aria-label="${esc(s('send'))}" ${disabled}>↑</button>
            </div>
          </div>
        </form>
      </div>
    </section>`;
  }

  async function refreshChatList() {
    try {
      const data = await api('/admin/api/chat/conversations');
      chat.conversations = data.conversations || [];
      const list = $('#chatList');
      if (list) {
        list.innerHTML = chatListHtml();
        bindChatList();
      }
    } catch {
      // the next route() retries
    }
  }

  function bindChatList() {
    $$('[data-chat-open]').forEach(button => button.addEventListener('click', async () => {
      chat.activeId = button.dataset.chatOpen;
      chat.model = '';
      chat.draft = '';
      // The list is visible on every page, so opening a chat from Settings
      // has to switch back to the chat page.
      if (location.hash !== '#/chat') location.hash = '#/chat';
      else await route();
    }));
    $$('[data-chat-del]').forEach(button => button.addEventListener('click', async () => {
      if (!confirm(s('deleteChat'))) return;
      try {
        await api('/admin/api/chat/conversations/' + encodeURIComponent(button.dataset.chatDel),
          { method: 'DELETE' });
        if (chat.activeId === button.dataset.chatDel) {
          chat.activeId = '';
          chat.messages = [];
        }
        toast(s('deleted'));
        await route();
      } catch (err) { toast(errorText(err), true); }
    }));
  }

  function nearBottom(box) {
    return !!box && box.scrollHeight - box.scrollTop - box.clientHeight < 160;
  }

  async function runStream(payload) {
    chat.busy = true;
    chat.controller = new AbortController();
    const sendButton = $('#chatSend');
    const stopButton = $('#chatStop');
    const meta = $('#chatMeta');
    const box = $('#chatMessages');
    const target = $('#chatStreaming .chat-text');
    if (sendButton) sendButton.disabled = true;
    if (stopButton) stopButton.hidden = false;
    if (meta) meta.textContent = s('streaming');

    let accumulated = '';
    let pending = '';
    let frame = 0;
    let messageId = '';
    let completed = false;
    let follow = true;
    const onScroll = () => { follow = nearBottom(box); };
    box?.addEventListener('scroll', onScroll, { passive: true });

    const paint = () => {
      frame = 0;
      if (!pending) return;
      if (target) target.appendChild(document.createTextNode(pending));
      pending = '';
      if (follow && box) box.scrollTop = box.scrollHeight;
    };
    const schedule = () => { if (!frame) frame = requestAnimationFrame(paint); };

    try {
      const response = await fetch('/admin/api/chat/stream', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-MinuAI': '1' },
        body: JSON.stringify(payload),
        signal: chat.controller.signal
      });
      if (!response.ok) throw new Error('HTTP ' + response.status);
      const reader = response.body.getReader();
      const decoder = new TextDecoder();
      let buffer = '';
      while (true) {
        const { value, done } = await reader.read();
        if (done) break;
        buffer += decoder.decode(value, { stream: true });
        let index;
        while ((index = buffer.indexOf('\n\n')) >= 0) {
          const frameText = buffer.slice(0, index);
          buffer = buffer.slice(index + 2);
          const line = frameText.split('\n').find(l => l.startsWith('data:'));
          if (!line) continue;
          const raw = line.slice(5).trim();
          if (!raw || raw === '[DONE]') continue;
          let event;
          try { event = JSON.parse(raw); } catch { continue; }
          if (event.type === 'start' && event.messageId) {
            const rows = box ? box.querySelectorAll('.chat-msg.mine') : [];
            const last = rows[rows.length - 1];
            if (last && !last.dataset.msgId) last.dataset.msgId = event.messageId;
            if (event.model && meta && chat.model === 'auto') {
              meta.textContent = s('modelAuto') + ' → ' + event.model;
            }
          } else if (event.type === 'delta' && event.text) {
            accumulated += event.text;
            pending += event.text;
            schedule();
          } else if (event.type === 'tool') {
            appendToolStep(event);
          } else if (event.type === 'tool-result') {
            resolveToolStep(event);
          } else if (event.type === 'fallback') {
            if (meta) meta.textContent = `${event.text} → ${event.detail}`;
            toast(s('fallbackNotice')
              .replace('{from}', event.text || '')
              .replace('{to}', event.detail || ''));
          } else if (event.type === 'context') {
            toast(s('contextSummarized'));
          } else if (event.type === 'error') {
            const message = errorText({ data: { error: event.errorCode }, message: event.errorMessage });
            if (!accumulated && target) target.textContent = message;
            toast(message, true);
          } else if (event.type === 'done') {
            messageId = event.messageId || '';
            completed = true;
            if (meta) meta.textContent = `${event.provider || ''} · ${event.model || ''} · ${event.ms || 0} ms`;
          }
        }
      }
    } catch (err) {
      if (err.name !== 'AbortError') toast(err.message || 'error', true);
    } finally {
      if (frame) { cancelAnimationFrame(frame); frame = 0; }
      box?.removeEventListener('scroll', onScroll);
      paint();
      chat.busy = false;
      chat.controller = null;
      if (sendButton) sendButton.disabled = false;
      if (stopButton) stopButton.hidden = true;
      const streaming = $('#chatStreaming');
      // Tool steps live inside the streaming bubble; keep them on the final row
      // so the user can still see what the agent did after the turn ends.
      const toolsHtml = $('#chatTools')?.innerHTML || '';
      if (streaming && accumulated) {
        streaming.outerHTML = messageHtml({ id: messageId, role: 'assistant', content: accumulated });
        if (toolsHtml) {
          const row = box?.querySelector('.chat-msg.theirs:last-child');
          const body = row?.querySelector('.chat-body');
          const text = body?.querySelector('.chat-text');
          if (body) {
            const holder = document.createElement('div');
            holder.className = 'chat-tools';
            holder.innerHTML = toolsHtml;
            body.insertBefore(holder, text || null);
          }
        }
        bindMessageActions();
        if (follow && box) box.scrollTop = box.scrollHeight;
      } else {
        streaming?.remove();
      }
      if (!completed && currentPage === 'chat') {
        // A stopped turn is stored as a partial reply; reload it so the row
        // gets its real message id and the edit/delete actions keep working.
        try { await refreshMessages(true); } catch { }
      }
      await refreshChatList();
      $('#chatInput')?.focus();
    }
    return accumulated;
  }

  async function sendChat() {
    const input = $('#chatInput');
    if (!input || chat.busy) return;
    const text = input.value.trim();
    if (!text) return;
    if (!chat.models.length) {
      toast(s('addProviderFirst'), true);
      return;
    }

    input.value = '';
    input.style.height = '';
    chat.draft = '';
    const box = $('#chatMessages');
    if (box) {
      box.querySelector('.chat-welcome')?.remove();
      box.querySelector('.empty')?.remove();
      box.insertAdjacentHTML('beforeend', messageHtml({ role: 'user', content: text }));
      box.insertAdjacentHTML('beforeend', streamingHtml());
      bindMessageActions();
      box.scrollTop = box.scrollHeight;
    }
    const attachmentIds = chat.attachments.map(attachment => attachment.id);
    chat.attachments = [];
    $('#chatAttachments')?.replaceChildren();

    // The conversation is created after the bubble is on screen so the
    // composer never feels blocked by a round trip.
    try {
      if (!chat.activeId) {
        const created = await api('/admin/api/chat/conversations',
          { method: 'POST', body: { model: chat.model || 'auto' } });
        chat.activeId = created.conversation.id;
      }
    } catch (err) {
      $('#chatMessages .chat-msg.theirs.streaming')?.remove();
      const last = $('#chatMessages .chat-msg.mine:last-child');
      if (last && !last.dataset.msgId) last.remove();
      input.value = text;
      toast(errorText(err), true);
      return;
    }

    await runStream({
      conversationId: chat.activeId,
      model: chat.model,
      text,
      projectId: chat.projectId,
      skillIds: chat.skillIds,
      reasoningEffort: chat.effort,
      attachmentIds
    });
  }

  async function regenerateMessage(messageId) {
    if (!chat.activeId || !messageId || chat.busy) return;
    const box = $('#chatMessages');
    const row = box?.querySelector(`[data-msg-id="${messageId}"]`);
    if (!box || !row) return;
    let dropping = false;
    [...box.children].forEach(child => {
      if (child === row) dropping = true;
      if (dropping) child.remove();
    });
    box.insertAdjacentHTML('beforeend', streamingHtml());
    bindMessageActions();
    box.scrollTop = box.scrollHeight;
    await runStream({
      conversationId: chat.activeId,
      model: chat.model,
      text: '',
      regenerateFrom: messageId,
      projectId: chat.projectId,
      skillIds: chat.skillIds,
      reasoningEffort: chat.effort,
      attachmentIds: []
    });
  }

  async function deleteMessage(messageId) {
    if (!chat.activeId || !messageId) return;
    if (!confirm(s('deleteMessageConfirm'))) return;
    try {
      await api('/admin/api/chat/conversations/' + encodeURIComponent(chat.activeId) +
        '/messages/' + encodeURIComponent(messageId), { method: 'DELETE' });
      chat.messages = chat.messages.filter(message => message.id !== messageId);
      $('#chatMessages')?.querySelector(`[data-msg-id="${messageId}"]`)?.remove();
      toast(s('deleted'));
    } catch (err) {
      toast(errorText(err), true);
    }
  }

  // ---------- page: overview ----------
  async function pageOverview() {
    const cards = [
      [s('totalProviders'), overview.providers || 0],
      [s('totalModels'), overview.models || 0],
      [s('totalKeys'), overview.keys || 0],
      [s('totalRequests'), overview.requests || 0]
    ].map(([label, value]) => `
      <div class="card stat">
        <div class="eyebrow">${esc(label)}</div>
        <div class="stat-value" dir="ltr">${esc(value)}</div>
      </div>`).join('');

    return `
      <div class="grid four">${cards}</div>
      <section class="card">
        <div class="card-head"><h2>${esc(s('baseUrlLabel'))}</h2></div>
        <div class="row">
          <code dir="ltr" class="mono">${esc((overview.baseUrl || '') + '/v1')}</code>
          <button class="btn small" id="copyBase" type="button">${esc(s('copy'))}</button>
        </div>
        <p class="hint">${esc(t('این آدرس را در برنامه‌ی سازگار با OpenAI وارد کنید و کلید API را از صفحه‌ی کلیدها بسازید.',
          'Point any OpenAI-compatible app at this address and create a key on the API keys page.'))}</p>
      </section>
      <section class="card">
        <div class="card-head"><h2>${esc(t('وضعیت', 'Status'))}</h2></div>
        <dl class="kv">
          <dt>${esc(s('totalProviders'))}</dt><dd dir="ltr">${esc(overview.providers || 0)}</dd>
          <dt>${esc(s('failures'))}</dt><dd dir="ltr">${esc(overview.failures || 0)}</dd>
          <dt>${esc(t('نسخه', 'Version'))}</dt><dd dir="ltr">${esc(overview.version || '')}</dd>
        </dl>
      </section>`;
  }

  // ---------- page: providers ----------
  async function pageProviders() {
    await loadPresets();
    const cards = state.providers.length
      ? state.providers.map(providerCard).join('')
      : emptyBox(t('هنوز ارائه‌دهنده‌ای اضافه نشده است.', 'No provider yet.'));
    return `
      <section class="card">
        <div class="card-head">
          <div>
            <h2>${esc(MR.k('providers'))}</h2>
            <p class="hint">${esc(t('برای هر سرویس می‌توانید چند حساب اضافه کنید؛ در خطاها حساب بعدی امتحان می‌شود.',
              'Add several accounts per service; on errors the next account is tried.'))}</p>
          </div>
          <button class="btn primary" id="addProvider" type="button">${esc(s('addProvider'))}</button>
        </div>
      </section>
      <div class="grid two">${cards}</div>`;
  }

  function providerCard(provider) {
    const accounts = provider.accounts.length
      ? provider.accounts.map(account => `
        <div class="node-row">
          <div class="node-main">
            <strong>${esc(account.name || account.id)}</strong>
            <span class="badge ${healthClass(account.health)}">${esc(healthText(account.health))}</span>
            ${account.hasKey ? '' : `<span class="badge bad">${esc(s('noAccount'))}</span>`}
            ${account.cooling ? `<span class="badge warn">${esc(t('استراحت', 'cooling'))}</span>` : ''}
            ${account.lastError ? `<span class="hint" style="color:var(--bad)">${esc(account.lastError)}</span>` : ''}
          </div>
          <div class="row">
            <button class="btn small" data-account-edit="${esc(provider.id)}|${esc(account.id)}" type="button">${esc(s('edit'))}</button>
            <button class="btn small danger" data-account-del="${esc(provider.id)}|${esc(account.id)}" type="button">${esc(s('delete'))}</button>
          </div>
        </div>`).join('')
      : `<p class="hint">${esc(s('noAccount'))}</p>`;
    return `
      <section class="card">
        <div class="card-head">
          <div>
            <h3>${esc(provider.name)}</h3>
            <div class="chips">
              <span class="chip">${esc(provider.protocol)}</span>
              <span class="badge ${healthClass(provider.health)}">${esc(healthText(provider.health))}</span>
              <span class="chip mono" dir="ltr">${esc(provider.baseUrl)}</span>
            </div>
          </div>
          <div class="row">
            <button class="btn small primary" data-provider-fetch="${esc(provider.id)}" type="button">${esc(s('fetchModels'))}</button>
            <button class="btn small" data-provider-test="${esc(provider.id)}" type="button">${esc(s('test'))}</button>
            <button class="btn small" data-provider-edit="${esc(provider.id)}" type="button">${esc(s('edit'))}</button>
            <button class="btn small danger" data-provider-del="${esc(provider.id)}" type="button">${esc(s('delete'))}</button>
          </div>
        </div>
        ${accounts}
        <button class="btn ghost small" data-account-add="${esc(provider.id)}" type="button">${esc(s('addAccount'))}</button>
      </section>`;
  }

  function providerForm(provider) {
    const options = presets.map(p =>
      `<option value="${esc(p.id)}" ${provider && provider.presetId === p.id ? 'selected' : ''}>${esc(p.name)}</option>`).join('');
    return `
      <form id="providerForm" class="stack">
        <div class="field"><label>${esc(s('provider'))}</label>
          <select name="presetId">${options}</select></div>
        <div class="field"><label>${esc(s('name'))}</label>
          <input name="name" value="${esc(provider ? provider.name : '')}" required></div>
        <div class="field"><label>${esc(s('baseUrl'))}</label>
          <input name="baseUrl" dir="ltr" value="${esc(provider ? provider.baseUrl : '')}" required></div>
        <div class="grid two">
          <div class="field"><label>${esc(s('protocol'))}</label>
            <select name="protocol">
              <option value="openai" ${!provider || provider.protocol === 'openai' ? 'selected' : ''}>OpenAI</option>
              <option value="anthropic" ${provider && provider.protocol === 'anthropic' ? 'selected' : ''}>Anthropic</option>
            </select></div>
          <div class="field"><label>${esc(s('timeout'))}</label>
            <input name="timeoutSeconds" type="number" min="5" max="600" value="${esc(provider ? provider.timeoutSeconds : 120)}"></div>
        </div>
        <label class="check"><input type="checkbox" name="enabled" ${!provider || provider.enabled ? 'checked' : ''}>
          <span>${esc(s('enabled'))}</span></label>
        <div class="row">
          <button class="btn primary" type="submit">${esc(s('save'))}</button>
          <button class="btn" type="button" data-close>${esc(s('cancel'))}</button>
        </div>
      </form>`;
  }

  function openProviderModal(provider) {
    openModal(provider ? s('edit') : s('addProvider'), providerForm(provider), body => {
      const form = $('#providerForm', body);
      form.presetId.addEventListener('change', () => {
        const preset = presets.find(p => p.id === form.presetId.value);
        if (!preset) return;
        if (preset.baseUrl) form.baseUrl.value = preset.baseUrl;
        form.protocol.value = preset.protocol === 'Anthropic' ? 'anthropic' : 'openai';
        if (!form.name.value) form.name.value = preset.name;
      });
      form.addEventListener('submit', async event => {
        event.preventDefault();
        try {
          await api('/admin/api/providers', {
            method: 'POST',
            body: {
              id: provider ? provider.id : '',
              name: form.name.value,
              presetId: form.presetId.value,
              baseUrl: form.baseUrl.value,
              protocol: form.protocol.value,
              timeoutSeconds: Number(form.timeoutSeconds.value) || 120,
              enabled: form.enabled.checked
            }
          });
          closeModal();
          toast(s('saved'));
          await reload();
          route();
        } catch (err) {
          toast(errorText(err), true);
        }
      });
    });
  }

  function openAccountModal(provider, account) {
    openModal(s('addAccount'), `
      <form id="accountForm" class="stack">
        <div class="field"><label>${esc(s('name'))}</label>
          <input name="name" value="${esc(account ? account.name : '')}"></div>
        <div class="field"><label>${esc(s('apiKey'))}</label>
          <input name="key" dir="ltr" autocomplete="off" spellcheck="false"
            placeholder="${account && account.hasKey ? esc(t('برای تغییر، کلید تازه وارد کنید', 'Enter a new key to replace')) : ''}"></div>
        <label class="check"><input type="checkbox" name="enabled" ${!account || account.enabled ? 'checked' : ''}>
          <span>${esc(s('enabled'))}</span></label>
        <div class="row">
          <button class="btn primary" type="submit">${esc(s('save'))}</button>
          <button class="btn" type="button" data-close>${esc(s('cancel'))}</button>
        </div>
      </form>`, body => {
      $('#accountForm', body).addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/providers/' + encodeURIComponent(provider.id) + '/accounts', {
            method: 'POST',
            body: {
              id: account ? account.id : '',
              name: form.name.value,
              key: form.key.value,
              enabled: form.enabled.checked
            }
          });
          closeModal();
          toast(s('saved'));
          await reload();
          route();
        } catch (err) {
          toast(errorText(err), true);
        }
      });
    });
  }

  // ---------- page: models ----------
  async function pageModels() {
    const rows = state.models.length
      ? state.models.map(model => `
        <tr>
          <td class="mono" dir="ltr">${esc(model.modelId)}</td>
          <td>${esc(model.displayName || '')}</td>
          <td class="mono" dir="ltr">${esc(model.providerId)}</td>
          <td>${model.isFree ? `<span class="badge ok">${esc(s('free'))}</span>` : ''}</td>
          <td><button class="btn small danger" data-model-del="${esc(model.providerId)}|${esc(model.modelId)}" type="button">${esc(s('delete'))}</button></td>
        </tr>`).join('')
      : `<tr><td colspan="5">${emptyBox(t('مدلی ثبت نشده است.', 'No model yet.'))}</td></tr>`;
    return `
      <section class="card">
        <div class="card-head">
          <div><h2>${esc(MR.k('models'))}</h2>
            <p class="hint">${esc(t('مدل‌ها را با شناسه‌ی دقیق ارائه‌دهنده اضافه کنید؛ در درگاه با نام مدل یا providerId/modelId صدا بزنید.',
              'Add models with the provider model id; call them by id or providerId/modelId.'))}</p></div>
          <button class="btn primary" id="addModel" type="button">${esc(s('addModel'))}</button>
        </div>
        <div class="table-wrap"><table><thead><tr>
          <th>${esc(s('model'))}</th><th>${esc(s('displayName'))}</th>
          <th>${esc(s('provider'))}</th><th></th><th></th>
        </tr></thead><tbody>${rows}</tbody></table></div>
      </section>`;
  }

  function openModelModal() {
    const options = state.providers.map(p =>
      `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join('');
    openModal(s('addModel'), `
      <form id="modelForm" class="stack">
        <div class="field"><label>${esc(s('provider'))}</label>
          <select name="providerId">${options}</select></div>
        <div class="field"><label>${esc(s('model'))}</label>
          <input name="modelId" dir="ltr" required></div>
        <div class="field"><label>${esc(s('displayName'))}</label>
          <input name="displayName"></div>
        <label class="check"><input type="checkbox" name="isFree"><span>${esc(s('free'))}</span></label>
        <div class="row">
          <button class="btn primary" type="submit">${esc(s('save'))}</button>
          <button class="btn" type="button" data-close>${esc(s('cancel'))}</button>
        </div>
      </form>`, body => {
      $('#modelForm', body).addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/models', {
            method: 'POST',
            body: {
              providerId: form.providerId.value,
              modelId: form.modelId.value,
              displayName: form.displayName.value,
              isFree: form.isFree.checked
            }
          });
          closeModal();
          toast(s('saved'));
          await reload();
          route();
        } catch (err) {
          toast(errorText(err), true);
        }
      });
    });
  }

  // ---------- page: keys ----------
  async function openFetchModelsModal(provider, button) {
    if (button) button.disabled = true;
    let data;
    try {
      data = await api('/admin/api/providers/' + encodeURIComponent(provider.id) + '/models');
    } catch (err) {
      toast(errorText(err), true);
      return;
    } finally {
      if (button) button.disabled = false;
    }
    if (!data.ok) {
      toast(`${s('fetchFailed')} · ${data.error || ('HTTP ' + data.status)}`, true);
      return;
    }
    const models = data.models || [];
    if (!models.length) {
      toast(s('noModelsFetched'), true);
      return;
    }
    const rows = models.map(model => `
      <label class="check model-row">
        <input type="checkbox" name="pick" value="${esc(model.id)}"
          ${model.added ? 'disabled' : 'checked'}>
        <span class="mono" dir="ltr">${esc(model.id)}</span>
        ${model.added ? `<span class="badge">${esc(s('alreadyAdded'))}</span>` : ''}
      </label>`).join('');
    openModal(`${s('fetchModels')} · ${provider.name}`, `
      <div class="stack">
        <p class="hint">${esc(models.length + ' ' + s('modelsFetched') + ' · ' + data.ms + ' ms')}</p>
        <div class="row">
          <button class="btn small" type="button" id="pickAll">${esc(s('selectAll'))}</button>
          <button class="btn small" type="button" id="pickNone">${esc(s('selectNone'))}</button>
        </div>
        <div class="model-picker">${rows}</div>
        <div class="row">
          <button class="btn primary" type="button" id="pickAdd">${esc(s('addSelected'))}</button>
          <button class="btn" type="button" data-close>${esc(s('cancel'))}</button>
        </div>
      </div>`, body => {
      $('#pickAll', body).addEventListener('click', () => {
        $$('input[name="pick"]', body).forEach(input => { if (!input.disabled) input.checked = true; });
      });
      $('#pickNone', body).addEventListener('click', () => {
        $$('input[name="pick"]', body).forEach(input => { input.checked = false; });
      });
      $('#pickAdd', body).addEventListener('click', async () => {
        const picked = $$('input[name="pick"]', body)
          .filter(input => input.checked && !input.disabled)
          .map(input => input.value);
        if (!picked.length) return;
        try {
          const result = await api('/admin/api/models/bulk',
            { method: 'POST', body: { providerId: provider.id, models: picked } });
          closeModal();
          toast(`${result.added} ${s('addedCount')}`);
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      });
    });
  }

  async function pageKeys() {
    const rows = state.keys.length
      ? state.keys.map(key => `
        <tr>
          <td>${esc(key.name)}</td>
          <td class="mono" dir="ltr">${esc(key.prefix)}…</td>
          <td>${esc(key.scope)}</td>
          <td>${key.revoked ? `<span class="badge bad">${esc(s('revoke'))}</span>` : `<span class="badge ok">${esc(s('enabled'))}</span>`}</td>
          <td class="muted" dir="ltr">${esc(fmtTime(key.createdAt))}</td>
          <td class="row">
            <button class="btn small" data-key-reveal="${esc(key.id)}" type="button">${esc(s('reveal'))}</button>
            <button class="btn small" data-key-revoke="${esc(key.id)}" type="button" ${key.revoked ? 'disabled' : ''}>${esc(s('revoke'))}</button>
            <button class="btn small danger" data-key-del="${esc(key.id)}" type="button">${esc(s('delete'))}</button>
          </td>
        </tr>`).join('')
      : `<tr><td colspan="6">${emptyBox(t('کلیدی ساخته نشده است.', 'No key yet.'))}</td></tr>`;
    return `
      <section class="card">
        <div class="card-head">
          <div><h2>${esc(MR.k('keys'))}</h2>
            <p class="hint">${esc(t('کلیدها فقط یک بار به‌صورت متن کامل نمایش داده می‌شوند، ولی هر وقت خواستید می‌توانید دوباره ببینید.',
              'Keys are shown in full when created and can be revealed again later.'))}</p></div>
          <button class="btn primary" id="newKey" type="button">${esc(s('newKey'))}</button>
        </div>
        <div class="table-wrap"><table><thead><tr>
          <th>${esc(s('name'))}</th><th>${esc(s('apiKey'))}</th><th>${esc(s('scope'))}</th>
          <th></th><th></th><th></th>
        </tr></thead><tbody>${rows}</tbody></table></div>
      </section>`;
  }

  function openKeyModal() {
    openModal(s('newKey'), `
      <form id="keyForm" class="stack">
        <div class="field"><label>${esc(s('name'))}</label><input name="name" value="MinuAI key"></div>
        <div class="field"><label>${esc(s('scope'))}</label>
          <select name="scope">
            <option value="all">${esc(s('allModels'))}</option>
            <option value="free">${esc(s('freeOnly'))}</option>
          </select></div>
        <div class="row">
          <button class="btn primary" type="submit">${esc(s('newKey'))}</button>
          <button class="btn" type="button" data-close>${esc(s('cancel'))}</button>
        </div>
      </form>`, body => {
      $('#keyForm', body).addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          const created = await api('/admin/api/keys', {
            method: 'POST',
            body: { name: form.name.value, scope: form.scope.value }
          });
          openModal(s('newKey'), `
            <p class="hint">${esc(s('keyCreated'))}</p>
            <div class="row"><code class="mono" dir="ltr" style="flex:1">${esc(created.secret)}</code>
              <button class="btn small" id="copyNewKey" type="button">${esc(s('copy'))}</button></div>
            <button class="btn primary wide" type="button" data-close>${esc(s('save'))}</button>`,
            inner => {
              $('#copyNewKey', inner).addEventListener('click', () => copy(created.secret));
            });
          await reload();
        } catch (err) {
          toast(errorText(err), true);
        }
      });
    });
  }

  // ---------- page: settings ----------
  async function pageSettingsHub() {
    const tabs = [
      ['connections', s('tabConnections')],
      ['google', s('tabGoogle')],
      ['models', s('tabModels')],
      ['keys', s('tabKeys')],
      ['gateway', s('tabGateway')],
      ['projects', s('tabProjects')],
      ['memory', s('tabMemory')],
      ['skills', s('tabSkills')],
      ['templates', s('tabTemplates')],
      ['schedules', s('tabSchedules')],
      ['connectors', s('tabConnectors')],
      ['mcp', s('tabMcp')],
      ['browser', s('tabBrowser')],
      ['usage', s('tabUsage')],
      ['parity', s('tabParity')],
      ['license', s('tabLicense')],
      ['general', s('tabGeneral')]
    ];
    const settingsPages = {
      google: pageGoogleAccounts,
      models: pageModels,
      keys: pageKeys,
      gateway: pageOverview,
      projects: pageProjects,
      memory: pageMemory,
      skills: pageSkills,
      templates: pageTemplates,
      schedules: pageSchedules,
      connectors: pageConnectors,
      mcp: pageMcp,
      browser: pageBrowser,
      usage: pageUsage,
      parity: pageParity,
      license: pageLicense,
      general: pageGeneral
    };
    const body = await (settingsPages[settingsTab] || pageProviders)();
    return `
      <div class="tabs">${tabs.map(([id, label]) => `
        <button class="tab-btn ${id === settingsTab ? 'active' : ''}" data-tab="${id}" type="button">${esc(label)}</button>`).join('')}</div>
      <div class="tab-body">${body}</div>`;
  }

  async function pageLicense() {
    await loadLicense();
    const l = license;
    const edition = l.edition === 'commercial' ? s('editionCommercial') : s('editionCommunity');
    const status = l.valid ? s('licenseValid') : s('licenseInvalid');
    const expires = l.expiresAt ? new Date(l.expiresAt).toLocaleDateString() : s('licenseNever');
    const rows = [
      [s('edition'), edition],
      [s('licenseState'), status + (l.state ? ' · ' + l.state : '')],
      [s('machineId'), l.machineId || '—'],
      [s('licenseCustomer'), l.customer || '—'],
      [s('licenseId'), l.licenseId || '—'],
      [s('licenseExpires'), expires],
      [s('licenseSeats'), l.seats || '—'],
      [s('licenseServer'), l.serverUrl || '—']
    ];
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabLicense'))}</h2></div>
        <p class="hint">${esc(s('licenseHint'))}</p>
        <dl class="kv">${rows.map(([key, value]) =>
          `<dt>${esc(key)}</dt><dd dir="ltr">${esc(value)}</dd>`).join('')}</dl>
        <div class="row">
          <button class="btn ghost small" id="licenseRefresh" type="button">${esc(s('refresh'))}</button>
          ${l.serverUrl
            ? `<button class="btn ghost small" id="licenseRevalidate" type="button">${esc(s('licenseRevalidate'))}</button>`
            : ''}
          ${l.licenseId
            ? `<button class="btn ghost small" id="licenseRemoveBtn" type="button">${esc(s('licenseRemove'))}</button>`
            : ''}
        </div>
      </section>`;
  }

  async function pageGeneral() {
    const settings = state.settings || {};
    return `
      <section class="card">
        <div class="card-head"><h2>${esc(s('tabGeneral'))}</h2></div>
        <form id="settingsForm" class="stack">
          <div class="grid two">
            <div class="field"><label>${esc(s('language'))}</label>
              <select name="language">
                <option value="fa" ${settings.language !== 'en' ? 'selected' : ''}>فارسی</option>
                <option value="en" ${settings.language === 'en' ? 'selected' : ''}>English</option>
              </select></div>
            <div class="field"><label>${esc(s('appearance'))}</label>
              <select name="theme">
                <option value="system" ${settings.theme === 'system' ? 'selected' : ''}>${esc(s('system'))}</option>
                <option value="light" ${settings.theme === 'light' ? 'selected' : ''}>${esc(s('light'))}</option>
                <option value="dark" ${settings.theme === 'dark' ? 'selected' : ''}>${esc(s('dark'))}</option>
              </select></div>
          </div>
          <label class="check"><input type="checkbox" name="requireKey" ${settings.requireKeyForLocalhost ? 'checked' : ''}>
            <span>${esc(s('requireKey'))}</span></label>
          <label class="check"><input type="checkbox" name="openBrowserOnStart" ${settings.openBrowserOnStart ? 'checked' : ''}>
            <span>${esc(s('openBrowser'))}</span></label>
          <label class="check"><input type="checkbox" name="startWithWindows" ${settings.startWithWindows ? 'checked' : ''}>
            <span>${esc(s('startWithWindows'))}</span></label>
          <label class="check"><input type="checkbox" name="notifyOnFinish" ${settings.notifyOnFinish ? 'checked' : ''}>
            <span>${esc(s('notifyOnFinish'))}</span></label>
          <label class="check"><input type="checkbox" name="allowShellInGoals" ${settings.allowShellInGoals ? 'checked' : ''}>
            <span>${esc(s('allowShellGoals'))}</span></label>
          <label class="check"><input type="checkbox" name="allowShellInChat" ${settings.allowShellInChat ? 'checked' : ''}>
            <span>${esc(s('allowShellChat'))}</span></label>
          <div class="grid two">
            <div class="field"><label>${esc(s('defaultEffort'))}</label>
              <select name="reasoningEffort">
                ${['', 'low', 'medium', 'high'].map(e => `<option value="${e}" ${(settings.reasoningEffort || '') === e ? 'selected' : ''}>${esc(e || s('effortAuto'))}</option>`).join('')}
              </select></div>
            <div class="field"><label>${esc(s('fileAccess'))}</label>
              <select name="fileAccessLevel">
                <option value="workspace" ${settings.fileAccessLevel !== 'readonly' ? 'selected' : ''}>${esc(s('accessWorkspace'))}</option>
                <option value="readonly" ${settings.fileAccessLevel === 'readonly' ? 'selected' : ''}>${esc(s('accessReadonly'))}</option>
              </select></div>
            <div class="field"><label>${esc(s('confirmPolicy'))}</label>
              <select name="confirmPolicy">
                <option value="manual" ${settings.confirmPolicy !== 'auto' ? 'selected' : ''}>${esc(s('confirmManual'))}</option>
                <option value="auto" ${settings.confirmPolicy === 'auto' ? 'selected' : ''}>${esc(s('confirmAuto'))}</option>
              </select></div>
            <div class="field"><label>${esc(s('browserPort'))}</label>
              <input name="browserPort" type="number" min="1024" max="65535" dir="ltr" value="${esc(settings.browserPort || 9222)}"></div>
            <div class="field"><label>${esc(s('imageProvider'))}</label>
              <select name="imageProviderId">
                <option value="">${esc(s('none'))}</option>
                ${state.providers.map(p => `<option value="${esc(p.id)}" ${p.id === settings.imageProviderId ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}
              </select></div>
            <div class="field"><label>${esc(s('imageModel'))}</label>
              <input name="imageModel" dir="ltr" value="${esc(settings.imageModel || '')}"></div>
            <div class="field"><label>${esc(s('fallbackModels'))}</label>
              <input name="fallbackModels" dir="ltr" placeholder="gpt-4o-mini, claude-haiku-4"
                value="${esc(settings.fallbackModels || '')}">
              <p class="hint">${esc(s('fallbackHint'))}</p></div>
            <div class="field"><label>${esc(s('preToolHook'))}</label>
              <input name="preToolHook" dir="ltr" placeholder="npm test"
                value="${esc(settings.preToolHook || '')}"></div>
            <div class="field"><label>${esc(s('postToolHook'))}</label>
              <input name="postToolHook" dir="ltr" placeholder="npm run lint"
                value="${esc(settings.postToolHook || '')}"></div>
            <div class="field"><label>${esc(s('updateFeed'))}</label>
              <input name="updateFeedUrl" dir="ltr" placeholder="https://example.com/minuai-update.json"
                value="${esc(settings.updateFeedUrl || '')}"></div>
            <div class="field"><label>${esc(s('updatePublicKey'))}</label>
              <input name="updatePublicKey" dir="ltr"
                value="${esc(settings.updatePublicKey || '')}"></div>
            <div class="field"><label>${esc(s('proxyUrl'))}</label>
              <input name="proxyUrl" dir="ltr" placeholder="http://127.0.0.1:1080"
                value="${esc(settings.proxyUrl || '')}">
              <p class="hint">${esc(s('proxyHint'))}</p></div>
            <div class="field"><label class="check"><input type="checkbox" name="proxyBypassLocal"
                ${settings.proxyBypassLocal !== false ? 'checked' : ''}>
                <span>${esc(s('proxyBypassLocal'))}</span></label></div>
          </div>
          <p class="hint">${esc(s('hookHint'))}</p>
          <p class="hint">${esc(s('updateHint'))}</p>
          <div class="row"><button class="btn primary" type="submit">${esc(s('save'))}</button></div>
        </form>
        <div class="row" style="margin-top:12px">
          <button class="btn ghost" id="updateCheck" type="button">${esc(s('checkUpdates'))}</button>
          <span class="hint" id="updateResult"></span>
        </div>
      </section>`;
  }

  // ---------- binding ----------
  function bindPage(page) {
    // Give every .field control an accessible name by linking its label
    // (the field templates render label and control as plain siblings).
    $$('.field').forEach(field => {
      const label = field.querySelector('label');
      const control = field.querySelector('input, select, textarea');
      if (!label || !control || control.id) return;
      const id = ((control.form && control.form.id) || 'f') + '-' + (control.name || control.type || 'x');
      if (document.getElementById(id)) return;
      control.id = id;
      label.htmlFor = id;
    });
    $$('[data-close]').forEach(button => button.addEventListener('click', closeModal));
    $('#copyBase')?.addEventListener('click', () => copy((overview.baseUrl || '') + '/v1'));
    bindMessageActions();
    $$('[data-tab]').forEach(button => button.addEventListener('click', async () => {
      settingsTab = button.dataset.tab;
      await route();
    }));
    $('#usageDays')?.addEventListener('change', async event => {
      usageDays = Number(event.target.value) || 30;
      await route();
    });

    if (page === 'chat') {
      const box = $('#chatMessages');
      if (box) box.scrollTop = box.scrollHeight;
      if (chat.busy) watchStreaming();
      bindChatList();
      const input = $('#chatInput');
      if (input) {
        const grow = () => {
          input.style.height = 'auto';
          input.style.height = Math.min(input.scrollHeight, 220) + 'px';
        };
        // A draft survives a trip to Settings and back.
        if (chat.draft) input.value = chat.draft;
        input.addEventListener('input', () => {
          chat.draft = input.value;
          grow();
        });
        grow();
      }
      $('#chatModel')?.addEventListener('change', async event => {
        chat.model = event.target.value;
        if (!chat.activeId) return;
        try {
          await api('/admin/api/chat/conversations/' + encodeURIComponent(chat.activeId),
            { method: 'POST', body: { model: chat.model } });
        } catch {
          // the next message still uses the chosen model
        }
      });
      $('#chatForm')?.addEventListener('submit', event => {
        event.preventDefault();
        sendChat();
      });
      $('#chatStop')?.addEventListener('click', () => chat.controller?.abort());
      $('#chatInput')?.addEventListener('keydown', event => {
        if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
          const matches = slashMatches(event.target.value);
          if (matches && matches.length) {
            event.preventDefault();
            runSlash(matches[Math.min(slashIndex, matches.length - 1)].id);
            return;
          }
          event.preventDefault();
          sendChat();
          return;
        }
        if (event.key === 'ArrowDown' && slashItems.length) {
          event.preventDefault();
          slashIndex = Math.min(slashIndex + 1, slashItems.length - 1);
          $$('#slashMenu .slash-item').forEach((element, position) =>
            element.classList.toggle('active', position === slashIndex));
        }
        if (event.key === 'ArrowUp' && slashItems.length) {
          event.preventDefault();
          slashIndex = Math.max(slashIndex - 1, 0);
          $$('#slashMenu .slash-item').forEach((element, position) =>
            element.classList.toggle('active', position === slashIndex));
        }
        if (event.key === 'Escape') {
          const menu = $('#slashMenu');
          if (menu && !menu.hidden) { menu.hidden = true; menu.innerHTML = ''; slashItems = []; }
        }
      });
      $('#chatInput')?.addEventListener('input', renderSlashMenu);
      $('#chatProject')?.addEventListener('change', event => {
        chat.projectId = event.target.value;
      });
      $('#chatEffort')?.addEventListener('change', event => {
        chat.effort = event.target.value;
      });
      $('#chatSkills')?.addEventListener('change', event => {
        chat.skillIds = Array.from(event.target.selectedOptions).map(option => option.value);
      });
      $('#chatAttach')?.addEventListener('change', uploadChatAttachments);
      const composer = $('#chatForm');
      if (composer) {
        ['dragenter', 'dragover'].forEach(type => composer.addEventListener(type, event => {
          event.preventDefault();
          composer.classList.add('drag');
        }));
        ['dragleave', 'drop'].forEach(type => composer.addEventListener(type, event => {
          event.preventDefault();
          composer.classList.remove('drag');
        }));
        composer.addEventListener('drop', event => {
          if (event.dataTransfer && event.dataTransfer.files.length)
            uploadFiles(event.dataTransfer.files);
        });
      }
      $('#chatInput')?.addEventListener('paste', event => {
        const files = Array.from((event.clipboardData && event.clipboardData.files) || []);
        if (files.length) {
          event.preventDefault();
          uploadFiles(files);
        }
      });
      $$('[data-att-del]').forEach(button => button.addEventListener('click', () => {
        chat.attachments = chat.attachments.filter(a => a.id !== button.dataset.attDel);
        route();
      }));
      $$('[data-att-copy]').forEach(button => button.addEventListener('click', () => {
        const chip = button.closest('.chip');
        const name = chip ? chip.textContent.replace('⧉', '').replace('×', '').trim() : '';
        copyAttachmentText(button.dataset.attCopy, name);
      }));
      $('#chatRefresh')?.addEventListener('click', refreshMessages);
      $('#chatChanges')?.addEventListener('click', async () => {
        if (!chat.activeId) return;
        try {
          const data = await api('/admin/api/chat/conversations/' +
            encodeURIComponent(chat.activeId) + '/changes');
          const changes = data.changes || [];
          openModal(s('chatChanges'), changes.length
            ? `<div class="cowork-changes">${changes.map(changeHtml).join('')}</div>`
            : emptyBox(s('changeEmpty')), body => {
              body.querySelectorAll('[data-change-revert]').forEach(button =>
                button.addEventListener('click', async () => {
                  if (!confirm(s('changeRevertConfirm'))) return;
                  try {
                    await api('/admin/api/checkpoints/' +
                      encodeURIComponent(button.dataset.changeRevert) + '/revert',
                      { method: 'POST', body: {} });
                    toast(s('changeReverted'));
                    closeModal();
                  } catch (err) { toast(errorText(err), true); }
                }));
            });
        } catch (err) { toast(errorText(err), true); }
      });
      $('#chatCopyAll')?.addEventListener('click', copyConversation);
      $('#chatPaste')?.addEventListener('click', pasteIntoComposer);
      $('#chatMic')?.addEventListener('click', () => listenIntoComposer($('#chatMic')));
      $('#exportMd')?.addEventListener('click', () => exportChat('md'));
      $('#exportHtml')?.addEventListener('click', () => exportChat('html'));
      $('#exportPdf')?.addEventListener('click', () => exportChat('pdf'));
    }

    if (page === 'cowork') {
      bindCowork();
    }

    if (page === 'computer') {
      bindComputer();
    }

    if (page === 'tools') {
      bindTools();
    }

    if (page === 'search') {
      $('#searchBtn')?.addEventListener('click', runGlobalSearch);
      $('#searchInput')?.addEventListener('keydown', event => {
        if (event.key === 'Enter') { event.preventDefault(); runGlobalSearch(); }
      });
    }

    if (page === 'settings' && settingsTab === 'connections') {
      $('#addProvider')?.addEventListener('click', () => openProviderModal(null));
      $$('[data-provider-edit]').forEach(button => button.addEventListener('click', () => {
        const provider = state.providers.find(p => p.id === button.dataset.providerEdit);
        if (provider) openProviderModal(provider);
      }));
      $$('[data-provider-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/providers/' + encodeURIComponent(button.dataset.providerDel), { method: 'DELETE' });
          toast(s('deleted'));
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-provider-test]').forEach(button => button.addEventListener('click', async () => {
        button.disabled = true;
        try {
          const result = await api('/admin/api/providers/' + encodeURIComponent(button.dataset.providerTest) + '/test',
            { method: 'POST', body: {} });
          toast(result.ok
            ? `${s('healthy')} · ${result.count} ${s('totalModels')} · ${result.ms} ms`
            : (result.error || 'error'), !result.ok);
        } catch (err) { toast(errorText(err), true); }
        finally { button.disabled = false; await reload(); route(); }
      }));
      $$('[data-provider-fetch]').forEach(button => button.addEventListener('click', async () => {
        const provider = state.providers.find(p => p.id === button.dataset.providerFetch);
        if (provider) await openFetchModelsModal(provider, button);
      }));
      $$('[data-account-add]').forEach(button => button.addEventListener('click', () => {
        const provider = state.providers.find(p => p.id === button.dataset.accountAdd);
        if (provider) openAccountModal(provider, null);
      }));
      $$('[data-account-edit]').forEach(button => button.addEventListener('click', () => {
        const [providerId, accountId] = button.dataset.accountEdit.split('|');
        const provider = state.providers.find(p => p.id === providerId);
        const account = provider?.accounts.find(a => a.id === accountId);
        if (provider && account) openAccountModal(provider, account);
      }));
      $$('[data-account-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        const [providerId, accountId] = button.dataset.accountDel.split('|');
        try {
          await api(`/admin/api/providers/${encodeURIComponent(providerId)}/accounts/${encodeURIComponent(accountId)}`,
            { method: 'DELETE' });
          toast(s('deleted'));
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'models') {
      $('#addModel')?.addEventListener('click', openModelModal);
      $$('[data-model-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        const [providerId, modelId] = button.dataset.modelDel.split('|');
        try {
          await api(`/admin/api/models?providerId=${encodeURIComponent(providerId)}&modelId=${encodeURIComponent(modelId)}`,
            { method: 'DELETE' });
          toast(s('deleted'));
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'keys') {
      $('#newKey')?.addEventListener('click', openKeyModal);
      $$('[data-key-reveal]').forEach(button => button.addEventListener('click', async () => {
        try {
          const data = await api('/admin/api/keys/' + encodeURIComponent(button.dataset.keyReveal) + '/secret');
          openModal(s('apiKey'), `
            <div class="row"><code class="mono" dir="ltr" style="flex:1">${esc(data.secret)}</code>
              <button class="btn small" id="copyRevealed" type="button">${esc(s('copy'))}</button></div>`,
            inner => $('#copyRevealed', inner).addEventListener('click', () => copy(data.secret)));
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-key-revoke]').forEach(button => button.addEventListener('click', async () => {
        try {
          await api('/admin/api/keys/' + encodeURIComponent(button.dataset.keyRevoke) + '/revoke',
            { method: 'POST', body: {} });
          toast(s('saved'));
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-key-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/keys/' + encodeURIComponent(button.dataset.keyDel), { method: 'DELETE' });
          toast(s('deleted'));
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'general') {
      $('#settingsForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/settings', {
            method: 'POST',
            body: {
              language: form.language.value,
              theme: form.theme.value,
              requireKey: form.requireKey.checked,
              openBrowserOnStart: form.openBrowserOnStart.checked,
              startWithWindows: form.startWithWindows.checked,
              notifyOnFinish: form.notifyOnFinish.checked,
              allowShellInGoals: form.allowShellInGoals.checked,
              allowShellInChat: form.allowShellInChat.checked,
              reasoningEffort: form.reasoningEffort.value,
              fileAccessLevel: form.fileAccessLevel.value,
              confirmPolicy: form.confirmPolicy.value,
              browserPort: Number(form.browserPort.value) || 9222,
              imageProviderId: form.imageProviderId.value,
              imageModel: form.imageModel.value,
              fallbackModels: form.fallbackModels.value,
              preToolHook: form.preToolHook.value,
              postToolHook: form.postToolHook.value,
              updateFeedUrl: form.updateFeedUrl.value,
              updatePublicKey: form.updatePublicKey.value,
              proxyUrl: form.proxyUrl.value,
              proxyBypassLocal: form.proxyBypassLocal.checked
            }
          });
          MR.lang = form.language.value;
          applyTheme(form.theme.value);
          toast(s('saved'));
          await reload();
          route();
        } catch (err) { toast(errorText(err), true); }
      });
      $('#updateCheck')?.addEventListener('click', async event => {
        const form = $('#settingsForm');
        const out = $('#updateResult');
        if (!form || !out) return;
        event.target.disabled = true;
        out.textContent = s('loading');
        try {
          const data = await api('/admin/api/update/check?feed=' +
            encodeURIComponent(form.updateFeedUrl.value) +
            '&key=' + encodeURIComponent(form.updatePublicKey.value));
          if (!data.ok) { out.textContent = data.error || s('updateCheckFailed'); return; }
          if (!data.available) { out.textContent = s('updateCurrent'); return; }
          out.textContent = s('updateAvailable').replace('{v}', data.version) + ' ';
          const button = document.createElement('button');
          button.className = 'btn small primary';
          button.type = 'button';
          button.textContent = s('updateDownload');
          button.addEventListener('click', async () => {
            button.disabled = true;
            try {
              const result = await api('/admin/api/update/download',
                { method: 'POST', body: { url: data.url, sha256: data.sha256 } });
              if (!result.ok) {
                toast(result.error || s('updateCheckFailed'), true);
                return;
              }
              toast(s('updateDownloaded').replace('{p}', result.path));
              if (!confirm(s('updateInstallConfirm'))) return;
              const applied = await api('/admin/api/update/apply', {
                method: 'POST',
                body: { url: data.url, sha256: data.sha256, confirm: true }
              });
              toast(applied.ok ? s('updateInstalling') : (applied.error || s('updateCheckFailed')),
                !applied.ok);
            } catch (err) { toast(errorText(err), true); }
            finally { button.disabled = false; }
          });
          out.appendChild(button);
        } catch (err) { out.textContent = errorText(err); }
        finally { event.target.disabled = false; }
      });
    }

    if (page === 'settings' && settingsTab === 'projects') {
      $('#addProject')?.addEventListener('click', () => openProjectModal(null));
      $$('[data-project-edit]').forEach(button => button.addEventListener('click', () => {
        openProjectModal(projects.find(p => p.id === button.dataset.projectEdit));
      }));
      $$('[data-project-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/projects/' + encodeURIComponent(button.dataset.projectDel),
            { method: 'DELETE' });
          toast(s('deleted'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-project-context]').forEach(button => button.addEventListener('click', async () => {
        const id = button.dataset.projectContext;
        try {
          const data = await api('/admin/api/projects/' + encodeURIComponent(id) + '/context');
          openModal('context.md', `
            <textarea id="contextText" rows="14" style="width:100%">${esc(data.text || '')}</textarea>
            <div class="row" style="margin-top:10px">
              <button class="btn primary" id="contextSave" type="button">${esc(s('save'))}</button>
            </div>`, inner => {
            $('#contextSave', inner).addEventListener('click', async () => {
              try {
                await api('/admin/api/projects/' + encodeURIComponent(id) + '/context',
                  { method: 'POST', body: { text: $('#contextText', inner).value } });
                toast(s('saved'));
                closeModal();
                await route();
              } catch (err) { toast(errorText(err), true); }
            });
          });
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-project-agents]').forEach(button => button.addEventListener('click', async () => {
        try {
          const data = await api('/admin/api/projects/' +
            encodeURIComponent(button.dataset.projectAgents) + '/agents');
          openModal('AGENTS.md', data.found
            ? `<pre class="mono" dir="ltr" style="white-space:pre-wrap">${esc(data.text)}</pre>`
            : `<div class="empty">${esc(s('noAgentsMd'))}</div>`);
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'memory') {
      $('#memoryForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        try {
          await api('/admin/api/memory', { method: 'POST', body: { text: event.target.text.value } });
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $$('[data-memory-del]').forEach(button => button.addEventListener('click', async () => {
        try {
          await api('/admin/api/memory/' + encodeURIComponent(button.dataset.memoryDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'skills') {
      $('#addSkill')?.addEventListener('click', () => openSkillModal(null));
      $$('[data-skill-edit]').forEach(button => button.addEventListener('click', async () => {
        try {
          const data = await api('/admin/api/skills/' + encodeURIComponent(button.dataset.skillEdit));
          openSkillModal(data);
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-skill-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/skills/' + encodeURIComponent(button.dataset.skillDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
      $('#marketLoad')?.addEventListener('click', async event => {
        const list = $('#marketList');
        const url = $('#marketUrl')?.value || '';
        const key = $('#marketKey')?.value || '';
        if (!list) return;
        event.target.disabled = true;
        list.innerHTML = `<div class="empty">${esc(s('loading'))}</div>`;
        try {
          const data = await api('/admin/api/marketplace?url=' + encodeURIComponent(url) +
            '&key=' + encodeURIComponent(key));
          if (!data.ok) {
            list.innerHTML = `<div class="notice bad">${esc(data.error || s('updateCheckFailed'))}</div>`;
            return;
          }
          const items = data.skills || [];
          list.innerHTML = items.length ? items.map(skill => `
            <div class="node-row">
              <div class="node-main"><strong>${esc(skill.name)}</strong>
                <span class="hint">${esc(skill.description || '')}</span></div>
              <button class="btn small" data-market-install="${esc(skill.id)}" type="button">${esc(s('marketInstall'))}</button>
            </div>`).join('') : emptyBox(s('marketEmpty'));
          $$('[data-market-install]').forEach(button => button.addEventListener('click', async () => {
            button.disabled = true;
            try {
              const result = await api('/admin/api/marketplace/install', {
                method: 'POST', body: { url, key, id: button.dataset.marketInstall }
              });
              toast(result.ok ? s('marketInstalled') : (result.error || s('updateCheckFailed')), !result.ok);
              if (result.ok) await route();
            } catch (err) { toast(errorText(err), true); }
            finally { button.disabled = false; }
          }));
        } catch (err) {
          list.innerHTML = `<div class="notice bad">${esc(errorText(err))}</div>`;
        } finally { event.target.disabled = false; }
      });
    }

    if (page === 'settings' && settingsTab === 'templates') {
      $('#templateForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/templates', { method: 'POST',
            body: { name: form.name.value, sourcePath: form.sourcePath.value } });
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $$('[data-template-use]').forEach(button => button.addEventListener('click', async () => {
        const name = prompt(s('newFileName'));
        if (name === null) return;
        try {
          const data = await api('/admin/api/templates/' +
            encodeURIComponent(button.dataset.templateUse) + '/use',
            { method: 'POST', body: { name } });
          downloadFile(data.path, '');
          toast(s('generated'));
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-template-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/templates/' + encodeURIComponent(button.dataset.templateDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'schedules') {
      $('#scheduleForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/schedules', { method: 'POST', body: {
            title: form.title.value, model: form.model.value,
            prompt: form.prompt.value, intervalMinutes: Number(form.intervalMinutes.value) || 60
          }});
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $$('[data-schedule-run]').forEach(button => button.addEventListener('click', async () => {
        button.disabled = true;
        try {
          const data = await api('/admin/api/schedules/' +
            encodeURIComponent(button.dataset.scheduleRun) + '/run', { method: 'POST', body: {} });
          toast(data.ok ? s('done') : (data.report || 'error'), !data.ok);
          await route();
        } catch (err) { toast(errorText(err), true); }
        finally { button.disabled = false; }
      }));
      $$('[data-schedule-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/schedules/' + encodeURIComponent(button.dataset.scheduleDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'google') {
      $('#googleConfigForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          const body = { clientId: form.clientId.value.trim() };
          if (form.clientSecret.value) body.clientSecret = form.clientSecret.value;
          await api('/admin/api/google/config', { method: 'POST', body });
          toast(s('googleConfigSaved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $('#googleLoginBtn')?.addEventListener('click', async event => {
        const button = event.target;
        button.disabled = true;
        toast(s('googleWaitingBrowser'));
        try {
          await api('/admin/api/google/login', { method: 'POST', body: {} });
          toast(s('googleLoginSuccess'));
          await route();
        } catch (err) {
          toast(errorText(err), true);
          button.disabled = false;
        }
      });
      $$('[data-google-switch]').forEach(button => button.addEventListener('click', async () => {
        try {
          await api('/admin/api/google/switch', {
            method: 'POST',
            body: { id: button.dataset.googleSwitch }
          });
          toast(s('googleSwitched'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-google-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/google/accounts/' + encodeURIComponent(button.dataset.googleDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'connectors') {
      $('#connectorForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/connectors', { method: 'POST', body: {
            name: form.name.value, method: form.method.value,
            baseUrl: form.baseUrl.value, headersJson: form.headersJson.value || '{}'
          }});
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $$('[data-connector-call]').forEach(button => button.addEventListener('click', async () => {
        const body = prompt(s('requestBody'), '{}');
        if (body === null) return;
        try {
          const data = await api('/admin/api/connectors/' +
            encodeURIComponent(button.dataset.connectorCall) + '/call',
            { method: 'POST', body: { body } });
          openModal(s('response'), `<pre class="mono" dir="ltr" style="white-space:pre-wrap">${
            esc('HTTP ' + data.status + '\n' + (data.error || '') + '\n' + (data.body || ''))}</pre>`);
        } catch (err) { toast(errorText(err), true); }
      }));
      $$('[data-connector-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/connectors/' + encodeURIComponent(button.dataset.connectorDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'mcp') {
      $('#mcpRefresh')?.addEventListener('click', async event => {
        const button = event.target;
        button.disabled = true;
        try {
          const data = await api('/admin/api/mcp/refresh', { method: 'POST', body: {} });
          toast(data.ok
            ? `${s('mcpToolsLoaded')}: ${(data.tools || []).length}`
            : (data.error || 'error'), !data.ok);
        } catch (err) { toast(errorText(err), true); }
        finally { button.disabled = false; }
      });
      $('#mcpForm')?.addEventListener('submit', async event => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/mcp', { method: 'POST', body: {
            name: form.name.value, command: form.command.value,
            arguments: form.arguments.value, workingDirectory: form.workingDirectory.value,
            transport: form.transport.value, url: form.url.value, enabled: true
          }});
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $$('[data-mcp-test]').forEach(button => button.addEventListener('click', async () => {
        button.disabled = true;
        try {
          const data = await api('/admin/api/mcp/' +
            encodeURIComponent(button.dataset.mcpTest) + '/test', { method: 'POST', body: {} });
          toast(data.ok
            ? `${s('tools')}: ${(data.tools || []).join(', ') || '—'} · ${s('resources')}: ${data.resources}`
            : (data.error || 'error'), !data.ok);
        } catch (err) { toast(errorText(err), true); }
        finally { button.disabled = false; }
      }));
      $$('[data-mcp-del]').forEach(button => button.addEventListener('click', async () => {
        if (!confirm(s('confirmDelete'))) return;
        try {
          await api('/admin/api/mcp/' + encodeURIComponent(button.dataset.mcpDel),
            { method: 'DELETE' });
          await route();
        } catch (err) { toast(errorText(err), true); }
      }));
    }

    if (page === 'settings' && settingsTab === 'browser') {
      $('#browserForm')?.addEventListener('submit', async (event) => {
        event.preventDefault();
        const form = event.target;
        try {
          await api('/admin/api/settings', { method: 'POST', body: {
            browserKind: form.browserKind.value,
            browserPath: form.browserPath.value,
            browserPort: Number(form.browserPort.value) || 9222
          } });
          state.settings = { ...(state.settings || {}), browserKind: form.browserKind.value,
            browserPath: form.browserPath.value, browserPort: Number(form.browserPort.value) || 9222 };
          toast(s('saved'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $('#browserDetect')?.addEventListener('click', async () => {
        try { await route(); toast(s('done')); } catch (err) { toast(errorText(err), true); }
      });
      $('#browserLaunch')?.addEventListener('click', async () => {
        try {
          const kind = $('#browserForm')?.browserKind?.value || '';
          const path = $('#browserForm')?.browserPath?.value || '';
          const data = await api('/admin/api/browser/launch', { method: 'POST', body: { browser: kind, path } });
          toast(data.ok ? `${s('launched')}${data.browser ? ' — ' + data.browser : ''} :${data.port}` : (data.error || 'error'), !data.ok);
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $('#browserGo')?.addEventListener('click', async () => {
        const url = $('#browserUrl').value.trim();
        if (!url) return;
        try {
          await api('/admin/api/browser/action', { method: 'POST', body: { action: 'navigate', url } });
          toast(s('done'));
          await route();
        } catch (err) { toast(errorText(err), true); }
      });
      $('#browserClick')?.addEventListener('click', async () => {
        try {
          await api('/admin/api/browser/action', { method: 'POST',
            body: { action: 'click', selector: $('#browserSelector').value } });
          toast(s('done'));
        } catch (err) { toast(errorText(err), true); }
      });
      $('#browserType')?.addEventListener('click', async () => {
        try {
          await api('/admin/api/browser/action', { method: 'POST', body: {
            action: 'type', selector: $('#browserSelector').value, text: $('#browserText').value } });
          toast(s('done'));
        } catch (err) { toast(errorText(err), true); }
      });
      loadBrowserStatus();
    }

    if (page === 'settings' && settingsTab === 'license') {
      $('#licenseRefresh')?.addEventListener('click', async () => {
        await loadLicense();
        await route();
      });
      $('#licenseRevalidate')?.addEventListener('click', async () => {
        try {
          const result = await api('/admin/api/license/revalidate', { method: 'POST', body: {} });
          toast(result.ok ? s('licenseValid') : s('licenseRevoked'), !result.ok);
          await loadLicense();
          if (licenseBlocked()) { showLicense(); return; }
          await route();
        } catch (err) {
          toast(errorText(err), true);
        }
      });
      $('#licenseRemoveBtn')?.addEventListener('click', async () => {
        if (!window.confirm(s('licenseRemove') + '?')) return;
        try {
          await api('/admin/api/license', { method: 'DELETE' });
          toast(s('licenseRemoved'));
          await loadLicense();
          if (licenseBlocked()) { showLicense(); return; }
          await route();
        } catch (err) {
          toast(errorText(err), true);
        }
      });
    }
  }

  // ---------- auth ----------
  function showAuth() {
    $('#boot').hidden = true;
    $('#app').hidden = true;
    $('#license').hidden = true;
    $('#auth').hidden = false;
    const hint = $('#authHint');
    hint.textContent = session.firstRun ? s('firstRun') : s('passwordHint');
    $('#authTitle') && ($('#authTitle').textContent = s('signIn'));
    $('#password').focus();
  }

  // Keys are pasted in many shapes (spaces, lowercase, missing dashes). Normalise
  // to the canonical MINU-XXXX-XXXX-XXXX-XXXX form the license server expects.
  function normalizeLicenseKey(value) {
    const raw = String(value || '').trim();
    if (!raw) return '';
    const compact = raw.replace(/\s+/g, '').toUpperCase();
    const body = compact.replace(/[^A-Z0-9]/g, '');
    const minu = body.match(/^MINU([A-Z0-9]{16})$/);
    if (minu) {
      const groups = minu[1].match(/.{4}/g) || [];
      return 'MINU-' + groups.join('-');
    }
    return compact;
  }

  // Seat-limit errors need the machine ID spelled out so the user can forward it.
  function licenseErrorText(err) {
    const code = (err && err.data && err.data.error) || '';
    if (code === 'seat_limit') {
      const machine = license.machineId || $('#licenseMachine')?.value || '';
      return s('seatLimitHint') + ' ' + machine;
    }
    return errorText(err);
  }

  async function loadLicense() {
    try {
      license = await api('/admin/api/license', { allowUnauthorized: true });
    } catch {
      license = { required: false, valid: true, state: '', edition: 'community',
        machineId: '', eulaAccepted: true };
    }
    return license;
  }

  function licenseBlocked() {
    return !!license.required && (!license.valid || !license.eulaAccepted);
  }

  function showLicense() {
    $('#boot').hidden = true;
    $('#app').hidden = true;
    $('#auth').hidden = true;
    $('#license').hidden = false;
    const machine = $('#licenseMachine');
    if (machine) machine.value = license.machineId || '';
    const eulaOnly = !!license.valid && !license.eulaAccepted;
    const wrap = $('#licenseKeyWrap');
    const online = $('#licenseOnline');
    const modes = $('#licenseMode');
    if (modes) modes.hidden = eulaOnly;
    if (wrap) wrap.hidden = eulaOnly || licenseMode !== 'offline';
    if (online) online.hidden = eulaOnly || licenseMode !== 'online';
    const server = $('#licenseServer');
    if (server && !server.value)
      server.value = license.serverUrl || 'http://127.0.0.1:20280';
    $$('[data-license-mode]').forEach(button =>
      button.classList.toggle('active', button.dataset.licenseMode === licenseMode));
    const button = $('#licenseActivate');
    if (button) button.textContent = eulaOnly ? s('acceptTerms') : s('activate');
    const error = $('#licenseError');
    if (error) error.textContent = '';
    if (!eulaOnly) {
      if (licenseMode === 'online') $('#licenseKeyOnline')?.focus();
      else $('#licenseKey')?.focus();
    }
  }

  async function afterLogin() {
    await loadLicense();
    if (licenseBlocked()) { showLicense(); return; }
    await showApp();
  }

  async function showApp() {
    $('#boot').hidden = true;
    $('#auth').hidden = true;
    $('#license').hidden = true;
    $('#app').hidden = false;
    await reload();
    await route();
    void checkUpdatesOnStart();
  }

  // A configured, signed update feed is checked once per launch; a failure or a
  // missing feed never blocks startup.
  async function checkUpdatesOnStart() {
    const feed = state.settings?.updateFeedUrl || '';
    const key = state.settings?.updatePublicKey || '';
    if (!feed || !key) return;
    try {
      const data = await api('/admin/api/update/check?feed=' + encodeURIComponent(feed) +
        '&key=' + encodeURIComponent(key));
      if (data?.ok && data.available) toast(s('updateAvailable').replace('{v}', data.version));
    } catch {
      // an update check must never disturb startup
    }
  }

  async function boot() {
    applyTheme(localStorage.getItem('minuai.theme') || 'system');
    try {
      session = await api('/admin/api/session', { allowUnauthorized: true });
    } catch {
      session = { authenticated: false, hasPassword: false, firstRun: true };
    }
    if (session.authenticated) await afterLogin();
    else showAuth();
  }

  $('#authForm').addEventListener('submit', async event => {
    event.preventDefault();
    const error = $('#authError');
    error.textContent = '';
    try {
      await api('/admin/api/login', {
        method: 'POST',
        allowUnauthorized: true,
        body: { password: $('#password').value, remember: $('#remember').checked }
      });
      session = await api('/admin/api/session', { allowUnauthorized: true });
      await afterLogin();
    } catch (err) {
      error.textContent = errorText(err);
    }
  });

  $('#licenseForm').addEventListener('submit', async event => {
    event.preventDefault();
    const error = $('#licenseError');
    error.textContent = '';
    try {
      if (license.valid && !license.eulaAccepted) {
        await api('/admin/api/eula', { method: 'POST', body: {} });
      } else {
        if (!$('#licenseEula').checked) {
          error.textContent = s('licenseEulaRequired');
          return;
        }
        if (licenseMode === 'online') {
          const serverUrl = $('#licenseServer').value.trim();
          const key = normalizeLicenseKey($('#licenseKeyOnline').value);
          if (!key) { error.textContent = s('licenseKeyOnline'); return; }
          $('#licenseKeyOnline').value = key;
          await api('/admin/api/license/online', {
            method: 'POST',
            body: { serverUrl, key }
          });
        } else {
          const raw = normalizeLicenseKey($('#licenseKey').value);
          if (/^MINU-/i.test(raw)) {
            licenseMode = 'online';
            $('#licenseKeyOnline').value = raw;
            showLicense();
            toast(s('offlineKeyLooksOnline'));
            return;
          }
          await api('/admin/api/license', {
            method: 'POST',
            body: { key: raw }
          });
        }
        toast(s('licenseActivated'));
      }
      await afterLogin();
    } catch (err) {
      error.textContent = licenseErrorText(err);
    }
  });

  $('#licenseCopy')?.addEventListener('click', () => {
    copy($('#licenseMachine').value);
  });
  $$('[data-license-mode]').forEach(button => button.addEventListener('click', () => {
    licenseMode = button.dataset.licenseMode === 'offline' ? 'offline' : 'online';
    showLicense();
  }));
  $('#licenseTheme')?.addEventListener('click', () => {
    const current = localStorage.getItem('minuai.theme') || 'system';
    const next = current === 'dark' ? 'light' : (current === 'light' ? 'system' : 'dark');
    applyTheme(next);
  });
  $('#licenseLang')?.addEventListener('click', () => {
    MR.lang = MR.lang === 'en' ? 'fa' : 'en';
    showLicense();
  });

  $('#authTheme').addEventListener('click', () => {
    const current = localStorage.getItem('minuai.theme') || 'system';
    const next = current === 'dark' ? 'light' : (current === 'light' ? 'system' : 'dark');
    applyTheme(next);
  });
  $('#authLang').addEventListener('click', () => {
    MR.lang = MR.lang === 'en' ? 'fa' : 'en';
    showAuth();
  });
  $('#themeBtn').addEventListener('click', () => {
    const current = localStorage.getItem('minuai.theme') || 'system';
    const next = current === 'dark' ? 'light' : (current === 'light' ? 'system' : 'dark');
    applyTheme(next);
  });
  $('#langBtn').addEventListener('click', () => {
    MR.lang = MR.lang === 'en' ? 'fa' : 'en';
    route();
  });
  $('#refreshBtn').addEventListener('click', async () => {
    await reload();
    route();
  });
  $('#modalClose').addEventListener('click', closeModal);
  $('#modal').addEventListener('click', event => {
    if (event.target === $('#modal')) closeModal();
  });
  $('#openSettings').addEventListener('click', () => { location.hash = '#/settings'; });
  $('#navChat').addEventListener('click', () => { location.hash = '#/chat'; });
  $('#navCowork').addEventListener('click', () => { location.hash = '#/cowork'; });
  $('#navComputer').addEventListener('click', () => { location.hash = '#/computer'; });
  $('#navTools').addEventListener('click', () => { location.hash = '#/tools'; });
  $('#navSearch').addEventListener('click', () => { location.hash = '#/search'; });
  document.addEventListener('keydown', event => {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      openPalette();
      return;
    }
    if (event.key !== 'Escape') return;
    if (currentPage !== 'computer' || !computer.detail?.running) return;
    event.preventDefault();
    $('#computerKill')?.click();
  });
  $('#chatNew').addEventListener('click', async () => {
    try {
      // A new chat starts on automatic model choice; the composer lets the
      // user pin a specific model for this chat at any time.
      chat.model = 'auto';
      chat.draft = '';
      const created = await api('/admin/api/chat/conversations',
        { method: 'POST', body: { model: chat.model } });
      chat.activeId = created.conversation.id;
      chat.messages = [];
      if (location.hash !== '#/chat') location.hash = '#/chat';
      else await route();
      $('#chatInput')?.focus();
    } catch (err) { toast(errorText(err), true); }
  });
  window.addEventListener('hashchange', route);

  boot();
})();
