// KeyPulse Settings Controller

(() => {
  const els = {
    enabled: document.getElementById('toggle-enabled'),
    enabledLabel: document.getElementById('enabled-label'),
    btnTestCopy: document.getElementById('btn-test-copy'),
    btnTestSave: document.getElementById('btn-test-save'),
    btnTestUndo: document.getElementById('btn-test-undo'),
    themeGrid: document.getElementById('theme-grid'),
    positionGrid: document.getElementById('position-grid'),
    rangeScale: document.getElementById('range-scale'),
    valScale: document.getElementById('val-scale'),
    rangeOpacity: document.getElementById('range-opacity'),
    valOpacity: document.getElementById('val-opacity'),
    rangeDuration: document.getElementById('range-duration'),
    valDuration: document.getElementById('val-duration'),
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

  function renderConfig(cfg) {
    if (!cfg) return;

    els.enabled.checked = !!cfg.enabled;
    els.enabledLabel.textContent = cfg.enabled ? '已开启' : '已暂停';

    els.themeGrid.querySelectorAll('.theme-card').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.theme === cfg.theme);
    });

    els.positionGrid.querySelectorAll('.pos-btn').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.pos === cfg.position);
    });

    els.rangeScale.value = String(cfg.scale ?? 1.0);
    els.valScale.textContent = `${Math.round((cfg.scale ?? 1.0) * 100)}%`;

    els.rangeOpacity.value = String(cfg.opacity ?? 0.96);
    els.valOpacity.textContent = `${Math.round((cfg.opacity ?? 0.96) * 100)}%`;

    els.rangeDuration.value = String(cfg.durationMs ?? 1800);
    els.valDuration.textContent = `${((cfg.durationMs ?? 1800) / 1000).toFixed(1)}s`;

    els.clipboardConfirm.checked = !!cfg.clipboardConfirm;
    els.clipboardPreview.checked = !!cfg.showClipboardPreview;
    els.clipboardPreview.disabled = !cfg.clipboardConfirm;

    els.soundEnabled.checked = !!cfg.soundEnabled;
    els.soundOptions.classList.toggle('is-disabled', !cfg.soundEnabled);

    els.soundStyleGroup.querySelectorAll('.seg-btn').forEach((btn) => {
      btn.classList.toggle('is-active', btn.dataset.style === cfg.soundStyle);
    });

    els.rangeVolume.value = String(cfg.soundVolume ?? 0.35);
    els.valVolume.textContent = `${Math.round((cfg.soundVolume ?? 0.35) * 100)}%`;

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

  function bindEvents() {
    els.enabled.addEventListener('change', () => {
      patchConfig({ enabled: els.enabled.checked });
    });

    els.btnTestCopy.addEventListener('click', () => window.keypulse?.testShortcut('copy'));
    els.btnTestSave.addEventListener('click', () => window.keypulse?.testShortcut('save'));
    els.btnTestUndo.addEventListener('click', () => window.keypulse?.testShortcut('undo'));

    els.themeGrid.addEventListener('click', (e) => {
      const btn = e.target.closest('.theme-card');
      if (!btn) return;
      patchConfig({ theme: btn.dataset.theme }, true);
    });

    els.positionGrid.addEventListener('click', (e) => {
      const btn = e.target.closest('.pos-btn');
      if (!btn) return;
      patchConfig({ position: btn.dataset.pos }, true);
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

    els.rangeDuration.addEventListener('input', () => {
      const val = parseInt(els.rangeDuration.value, 10);
      els.valDuration.textContent = `${(val / 1000).toFixed(1)}s`;
      patchConfig({ durationMs: val });
    });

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

    els.rangeVolume.addEventListener('change', () => {
      window.keypulse?.testShortcut('copy');
    });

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
    bindEvents();
    if (!window.keypulse) return;
    const cfg = await window.keypulse.getConfig();
    renderConfig(cfg);
    window.keypulse.onConfigChanged(renderConfig);
  }

  init();
})();
