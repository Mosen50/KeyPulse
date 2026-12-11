// KeyPulse Settings Controller (V2: Tabbed UI, Liquid Glass, 9-grid position, granular shortcut filters)

(() => {
  const FILTER_ITEMS = [
    { key: 'copy', name: '复制', keys: 'Ctrl+C' },
    { key: 'cut', name: '剪切', keys: 'Ctrl+X' },
    { key: 'paste', name: '粘贴', keys: 'Ctrl+V' },
    { key: 'undo', name: '撤销', keys: 'Ctrl+Z' },
    { key: 'redo', name: '重做', keys: 'Ctrl+Y / Ctrl+Shift+Z' },
    { key: 'save', name: '保存', keys: 'Ctrl+S / Ctrl+Shift+S' },
    { key: 'select_all', name: '全选', keys: 'Ctrl+A' },
    { key: 'find', name: '查找', keys: 'Ctrl+F' },
    { key: 'close', name: '关闭', keys: 'Ctrl+W / Alt+F4' },
    { key: 'screenshot', name: '截图', keys: 'Win+Shift+S / PrtSc' },
    { key: 'clipboard_history', name: '剪贴板历史', keys: 'Win+V' },
    { key: 'switch_app', name: '切换窗口', keys: 'Alt+Tab' },
    { key: 'lock', name: '锁屏', keys: 'Win+L' },
    { key: 'function_keys', name: '功能键', keys: 'F1–F12 / Insert / Pause' },
    { key: 'other_combos', name: '其他组合键', keys: 'Ctrl / Alt / Win 组合' },
  ];

  const els = {
    enabled: document.getElementById('toggle-enabled'),
    enabledLabel: document.getElementById('enabled-label'),
    btnTestCopy: document.getElementById('btn-test-copy'),
    btnTestSave: document.getElementById('btn-test-save'),
    btnTestUndo: document.getElementById('btn-test-undo'),
    rangeQuickScale: document.getElementById('range-quick-scale'),
    valQuickScale: document.getElementById('val-quick-scale'),
    rangeQuickVolume: document.getElementById('range-quick-volume'),
    valQuickVolume: document.getElementById('val-quick-volume'),
    tabBar: document.getElementById('tab-bar'),
    themeGrid: document.getElementById('theme-grid'),
    glassControl: document.getElementById('glass-control'),
    rangeGlass: document.getElementById('range-glass'),
    valGlass: document.getElementById('val-glass'),
    densityGroup: document.getElementById('density-group'),
    rangeScale: document.getElementById('range-scale'),
    valScale: document.getElementById('val-scale'),
    rangeOpacity: document.getElementById('range-opacity'),
    valOpacity: document.getElementById('val-opacity'),
    rangeRadius: document.getElementById('range-radius'),
    valRadius: document.getElementById('val-radius'),
    rangeDuration: document.getElementById('range-duration'),
    valDuration: document.getElementById('val-duration'),
    actionLabel: document.getElementById('toggle-action-label'),
    repeatBadge: document.getElementById('toggle-repeat-badge'),
    positionGrid: document.getElementById('position-grid'),
    rangeOffsetX: document.getElementById('range-offset-x'),
    valOffsetX: document.getElementById('val-offset-x'),
    rangeOffsetY: document.getElementById('range-offset-y'),
    valOffsetY: document.getElementById('val-offset-y'),
    btnResetOffset: document.getElementById('btn-reset-offset'),
    filterGrid: document.getElementById('filter-grid'),
    presetAll: document.getElementById('preset-all'),
    presetCopyOnly: document.getElementById('preset-copy-only'),
    presetEditing: document.getElementById('preset-editing'),
    inputIgnoreCombo: document.getElementById('input-ignore-combo'),
    btnAddIgnore: document.getElementById('btn-add-ignore'),
    ignoredList: document.getElementById('ignored-list'),
    clipboardConfirm: document.getElementById('toggle-clipboard-confirm'),
    clipboardPreview: document.getElementById('toggle-clipboard-preview'),
    soundEnabled: document.getElementById('toggle-sound'),
    soundOptions: document.getElementById('sound-options'),
    soundStyleGroup: document.getElementById('sound-style-group'),
    rangeVolume: document.getElementById('range-volume'),
    valVolume: document.getElementById('val-volume'),
    allKeys: document.getElementById('toggle-all-keys'),
    autostart: document.getElementById('toggle-autostart'),
    btnReset: document.getElementById('btn-reset'),
  };

  let currentConfig = null;
  const filterCheckboxes = new Map();

  function buildFilterGrid() {
    els.filterGrid.textContent = '';
    for (const item of FILTER_ITEMS) {
      const label = document.createElement('label');
      label.className = 'filter-card';

      const meta = document.createElement('div');
      meta.className = 'filter-meta';
      const nameEl = document.createElement('span');
      nameEl.className = 'filter-name';
      nameEl.textContent = item.name;
      const keysEl = document.createElement('span');
      keysEl.className = 'filter-keys';
      keysEl.textContent = item.keys;
      meta.append(nameEl, keysEl);

      const input = document.createElement('input');
      input.type = 'checkbox';
      input.className = 'ios-switch';
      input.dataset.filterKey = item.key;
      input.addEventListener('change', () => {
        patchConfig({ shortcutFilters: { [item.key]: input.checked } });
      });

      filterCheckboxes.set(item.key, input);
      label.append(meta, input);
      els.filterGrid.appendChild(label);
    }
  }

  function renderIgnoredList(combos) {
    els.ignoredList.textContent = '';
    if (!Array.isArray(combos) || combos.length === 0) {
      const empty = document.createElement('span');
      empty.className = 'ignored-empty';
      empty.textContent = '暂无屏蔽的自定义快捷键';
      els.ignoredList.appendChild(empty);
      return;
    }

    for (const combo of combos) {
      const chip = document.createElement('span');
      chip.className = 'ignored-chip';
      const text = document.createElement('span');
      text.textContent = combo;
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'ignored-remove';
      btn.textContent = '×';
      btn.title = `取消屏蔽 ${combo}`;
      btn.addEventListener('click', () => {
        const next = (currentConfig?.ignoredCombos || []).filter(
          (item) => item.toLowerCase() !== combo.toLowerCase()
        );
        patchConfig({ ignoredCombos: next });
      });
      chip.append(text, btn);
      els.ignoredList.appendChild(chip);
    }
  }

  function renderConfig(cfg) {
    if (!cfg) return;
    currentConfig = cfg;

    els.enabled.checked = !!cfg.enabled;
    els.enabledLabel.textContent = cfg.enabled ? '已开启' : '已暂停';

    els.themeGrid.querySelectorAll('.theme-card').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.theme === cfg.theme);
    });

    const isGlass = typeof cfg.theme === 'string' && cfg.theme.startsWith('liquid-glass');
    els.glassControl.classList.toggle('is-dimmed', !isGlass);
    els.rangeGlass.value = String(cfg.glassIntensity ?? 0.8);
    els.valGlass.textContent = `${Math.round((cfg.glassIntensity ?? 0.8) * 100)}%`;

    els.densityGroup.querySelectorAll('.seg-btn').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.density === (cfg.density || 'comfortable'));
    });

    const scaleVal = cfg.scale ?? 1.0;
    const scalePct = `${Math.round(scaleVal * 100)}%`;
    els.rangeScale.value = String(scaleVal);
    els.valScale.textContent = scalePct;
    els.rangeQuickScale.value = String(scaleVal);
    els.valQuickScale.textContent = scalePct;

    els.rangeOpacity.value = String(cfg.opacity ?? 0.96);
    els.valOpacity.textContent = `${Math.round((cfg.opacity ?? 0.96) * 100)}%`;

    els.rangeRadius.value = String(cfg.borderRadius ?? 20);
    els.valRadius.textContent = `${Math.round(cfg.borderRadius ?? 20)}px`;

    els.rangeDuration.value = String(cfg.durationMs ?? 1800);
    els.valDuration.textContent = `${((cfg.durationMs ?? 1800) / 1000).toFixed(1)}s`;

    els.actionLabel.checked = cfg.showActionLabel !== false;
    els.repeatBadge.checked = cfg.showRepeatBadge !== false;

    els.positionGrid.querySelectorAll('.pos-cell').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.pos === cfg.position);
    });

    const ox = Math.round(cfg.offsetX ?? 0);
    const oy = Math.round(cfg.offsetY ?? 0);
    els.rangeOffsetX.value = String(ox);
    els.valOffsetX.textContent = `${ox} px`;
    els.rangeOffsetY.value = String(oy);
    els.valOffsetY.textContent = `${oy} px`;

    const filters = cfg.shortcutFilters || {};
    for (const [key, input] of filterCheckboxes.entries()) {
      input.checked = filters[key] !== false;
    }

    renderIgnoredList(cfg.ignoredCombos || []);

    els.clipboardConfirm.checked = !!cfg.clipboardConfirm;
    els.clipboardPreview.checked = !!cfg.showClipboardPreview;
    els.clipboardPreview.disabled = !cfg.clipboardConfirm;

    els.soundEnabled.checked = !!cfg.soundEnabled;
    els.soundOptions.classList.toggle('is-disabled', !cfg.soundEnabled);

    els.soundStyleGroup.querySelectorAll('.seg-btn').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.style === cfg.soundStyle);
    });

    const volVal = cfg.soundEnabled ? (cfg.soundVolume ?? 0.35) : 0;
    els.rangeVolume.value = String(cfg.soundVolume ?? 0.35);
    els.valVolume.textContent = `${Math.round((cfg.soundVolume ?? 0.35) * 100)}%`;
    els.rangeQuickVolume.value = String(volVal);
    els.valQuickVolume.textContent = volVal <= 0.001 ? '静音' : `${Math.round(volVal * 100)}%`;

    els.allKeys.checked = !!cfg.showAllKeys;
    els.autostart.checked = !!cfg.launchAtLogin;
  }

  async function patchConfig(partial, triggerPreview = false) {
    if (!window.keypulse) return;
    const updated = await window.keypulse.updateConfig(partial);
    renderConfig(updated);
    if (triggerPreview) {
      window.keypulse.testShortcut('copy');
    }
  }

  function formatCapturedKey(e) {
    const modOnly = new Set(['Control', 'Shift', 'Alt', 'Meta']);
    if (modOnly.has(e.key)) return null;

    const parts = [];
    if (e.ctrlKey) parts.push('Ctrl');
    if (e.shiftKey) parts.push('Shift');
    if (e.altKey) parts.push('Alt');
    if (e.metaKey) parts.push('Win');

    let mainKey = e.key;
    if (mainKey === ' ') mainKey = 'Space';
    else if (mainKey === 'Escape') mainKey = 'Esc';
    else if (mainKey === 'ArrowUp') mainKey = '↑';
    else if (mainKey === 'ArrowDown') mainKey = '↓';
    else if (mainKey === 'ArrowLeft') mainKey = '←';
    else if (mainKey === 'ArrowRight') mainKey = '→';
    else if (mainKey.length === 1) mainKey = mainKey.toUpperCase();

    parts.push(mainKey);
    return parts.join('+');
  }

  function addIgnoredCombo() {
    const raw = els.inputIgnoreCombo.value.trim();
    if (!raw) return;
    const existing = currentConfig?.ignoredCombos || [];
    if (!existing.some((item) => item.toLowerCase() === raw.toLowerCase())) {
      patchConfig({ ignoredCombos: [...existing, raw] });
    }
    els.inputIgnoreCombo.value = '';
  }

  function applyFilterPreset(enabledKeys) {
    const next = {};
    for (const item of FILTER_ITEMS) {
      next[item.key] = enabledKeys === 'all' ? true : enabledKeys.has(item.key);
    }
    patchConfig({ shortcutFilters: next });
  }

  function bindEvents() {
    // Tab switching
    els.tabBar.addEventListener('click', (e) => {
      const btn = e.target.closest('.tab-btn');
      if (!btn) return;
      const target = btn.dataset.tab;
      els.tabBar.querySelectorAll('.tab-btn').forEach((b) => {
        b.classList.toggle('is-active', b === btn);
      });
      document.querySelectorAll('.tab-panel').forEach((panel) => {
        panel.classList.toggle('is-active', panel.id === `tab-${target}`);
      });
    });

    els.enabled.addEventListener('change', () => {
      patchConfig({ enabled: els.enabled.checked });
    });

    els.btnTestCopy.addEventListener('click', () => window.keypulse?.testShortcut('copy'));
    els.btnTestSave.addEventListener('click', () => window.keypulse?.testShortcut('save'));
    els.btnTestUndo.addEventListener('click', () => window.keypulse?.testShortcut('undo'));

    els.rangeQuickScale.addEventListener('input', () => {
      const val = parseFloat(els.rangeQuickScale.value);
      const pct = `${Math.round(val * 100)}%`;
      els.valQuickScale.textContent = pct;
      els.valScale.textContent = pct;
      els.rangeScale.value = String(val);
      patchConfig({ scale: val });
    });
    els.rangeQuickScale.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.rangeQuickVolume.addEventListener('input', () => {
      const val = parseFloat(els.rangeQuickVolume.value);
      els.valQuickVolume.textContent = val <= 0.001 ? '静音' : `${Math.round(val * 100)}%`;
      els.valVolume.textContent = `${Math.round(val * 100)}%`;
      els.rangeVolume.value = String(val);
      patchConfig({ soundEnabled: val > 0.001, soundVolume: val });
    });
    els.rangeQuickVolume.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.themeGrid.addEventListener('click', (e) => {
      const btn = e.target.closest('.theme-card');
      if (!btn) return;
      patchConfig({ theme: btn.dataset.theme }, true);
    });

    els.rangeGlass.addEventListener('input', () => {
      const val = parseFloat(els.rangeGlass.value);
      els.valGlass.textContent = `${Math.round(val * 100)}%`;
      patchConfig({ glassIntensity: val });
    });
    els.rangeGlass.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.densityGroup.addEventListener('click', (e) => {
      const btn = e.target.closest('.seg-btn');
      if (!btn) return;
      patchConfig({ density: btn.dataset.density }, true);
    });

    els.rangeScale.addEventListener('input', () => {
      const val = parseFloat(els.rangeScale.value);
      els.valScale.textContent = `${Math.round(val * 100)}%`;
      patchConfig({ scale: val });
    });

    els.rangeOpacity.addEventListener('input', () => {
      const val = parseFloat(els.rangeOpacity.value);
      els.valOpacity.textContent = `${Math.round(val * 100)}%`;
      patchConfig({ opacity: val });
    });

    els.rangeRadius.addEventListener('input', () => {
      const val = parseInt(els.rangeRadius.value, 10);
      els.valRadius.textContent = `${val}px`;
      patchConfig({ borderRadius: val });
    });
    els.rangeRadius.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.rangeDuration.addEventListener('input', () => {
      const val = parseInt(els.rangeDuration.value, 10);
      els.valDuration.textContent = `${(val / 1000).toFixed(1)}s`;
      patchConfig({ durationMs: val });
    });

    els.actionLabel.addEventListener('change', () => {
      patchConfig({ showActionLabel: els.actionLabel.checked }, true);
    });

    els.repeatBadge.addEventListener('change', () => {
      patchConfig({ showRepeatBadge: els.repeatBadge.checked });
    });

    els.positionGrid.addEventListener('click', (e) => {
      const btn = e.target.closest('.pos-cell');
      if (!btn) return;
      patchConfig({ position: btn.dataset.pos }, true);
    });

    els.rangeOffsetX.addEventListener('input', () => {
      const val = parseInt(els.rangeOffsetX.value, 10);
      els.valOffsetX.textContent = `${val} px`;
      patchConfig({ offsetX: val });
    });
    els.rangeOffsetX.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.rangeOffsetY.addEventListener('input', () => {
      const val = parseInt(els.rangeOffsetY.value, 10);
      els.valOffsetY.textContent = `${val} px`;
      patchConfig({ offsetY: val });
    });
    els.rangeOffsetY.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.btnResetOffset.addEventListener('click', () => {
      patchConfig({ offsetX: 0, offsetY: 0 }, true);
    });

    // Filter presets
    els.presetAll.addEventListener('click', () => applyFilterPreset('all'));
    els.presetCopyOnly.addEventListener('click', () => applyFilterPreset(new Set(['copy', 'cut'])));
    els.presetEditing.addEventListener('click', () =>
      applyFilterPreset(new Set(['copy', 'cut', 'paste', 'undo', 'redo', 'save', 'select_all', 'find']))
    );

    // Interactive shortcut capture in custom ignore box
    els.inputIgnoreCombo.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault();
        addIgnoredCombo();
        return;
      }
      if (e.ctrlKey || e.altKey || e.metaKey || /^F([1-9]|1[0-2])$/.test(e.key)) {
        const formatted = formatCapturedKey(e);
        if (formatted) {
          e.preventDefault();
          els.inputIgnoreCombo.value = formatted;
        }
      }
    });
    els.btnAddIgnore.addEventListener('click', addIgnoredCombo);

    els.clipboardConfirm.addEventListener('change', () => {
      patchConfig({ clipboardConfirm: els.clipboardConfirm.checked });
    });

    els.clipboardPreview.addEventListener('change', () => {
      patchConfig({ showClipboardPreview: els.clipboardPreview.checked }, true);
    });

    els.soundEnabled.addEventListener('change', () => {
      patchConfig({ soundEnabled: els.soundEnabled.checked }, els.soundEnabled.checked);
    });

    els.soundStyleGroup.addEventListener('click', (e) => {
      const btn = e.target.closest('.seg-btn');
      if (!btn) return;
      patchConfig({ soundStyle: btn.dataset.style }, true);
    });

    els.rangeVolume.addEventListener('input', () => {
      const val = parseFloat(els.rangeVolume.value);
      els.valVolume.textContent = `${Math.round(val * 100)}%`;
      patchConfig({ soundVolume: val });
    });
    els.rangeVolume.addEventListener('change', () => window.keypulse?.testShortcut('copy'));

    els.allKeys.addEventListener('change', () => {
      patchConfig({ showAllKeys: els.allKeys.checked });
    });

    els.autostart.addEventListener('change', () => {
      patchConfig({ launchAtLogin: els.autostart.checked });
    });

    els.btnReset.addEventListener('click', async () => {
      if (!window.keypulse) return;
      const cfg = await window.keypulse.resetConfig();
      renderConfig(cfg);
      window.keypulse.testShortcut('copy');
    });
  }

  async function init() {
    buildFilterGrid();
    bindEvents();
    if (!window.keypulse) return;
    const cfg = await window.keypulse.getConfig();
    renderConfig(cfg);
    window.keypulse.onConfigChanged(renderConfig);
  }

  init();
})();
