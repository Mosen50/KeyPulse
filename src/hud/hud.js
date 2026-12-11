// KeyPulse HUD Controller
// Handles tactile capsule lifecycle, Liquid Glass optical layers, repeat merging, and verified clipboard feedback.

(() => {
  const stage = document.getElementById('hud-stage');
  const MAX_CAPSULES = 2;
  const MODIFIER_KEYS = new Set(['Ctrl', 'Shift', 'Alt', 'Win']);

  const ACTION_META = {
    copy: { label: '复制', tone: '' },
    cut: { label: '剪切', tone: '' },
    paste: { label: '粘贴', tone: 'tone-sky' },
    undo: { label: '撤销', tone: 'tone-amber' },
    redo: { label: '重做', tone: 'tone-amber' },
    save: { label: '保存', tone: 'tone-indigo' },
    select_all: { label: '全选', tone: '' },
    find: { label: '查找', tone: '' },
    close: { label: '关闭', tone: '' },
    screenshot: { label: '截图', tone: 'tone-sky' },
    clipboard_history: { label: '剪贴板', tone: 'tone-sky' },
    switch_app: { label: '切换窗口', tone: '' },
    lock: { label: '锁屏', tone: '' },
  };

  let config = {
    enabled: true,
    theme: 'obsidian',
    position: 'bottom-center',
    scale: 1.0,
    opacity: 0.96,
    borderRadius: 20,
    glassIntensity: 0.8,
    density: 'comfortable',
    showActionLabel: true,
    showRepeatBadge: true,
    durationMs: 1800,
    clipboardConfirm: true,
    showClipboardPreview: true,
    soundEnabled: true,
    soundVolume: 0.35,
    soundStyle: 'soft',
  };

  // Active capsules ordered oldest -> newest
  const activeCapsules = [];
  const capsuleById = new Map();

  function applyConfig(next) {
    if (!next || typeof next !== 'object') return;
    config = { ...config, ...next };
    document.body.dataset.theme = config.theme || 'obsidian';
    document.body.dataset.position = config.position || 'bottom-center';
    document.body.dataset.density = config.density || 'comfortable';
    document.documentElement.style.setProperty('--hud-scale', String(config.scale ?? 1.0));
    document.documentElement.style.setProperty('--hud-opacity', String(config.opacity ?? 0.96));
    document.documentElement.style.setProperty('--hud-radius', `${config.borderRadius ?? 20}px`);
    document.documentElement.style.setProperty('--glass-intensity', String(config.glassIntensity ?? 0.8));

    if (window.KeyPulseSound) {
      window.KeyPulseSound.configure(config);
    }
    if (!config.showClipboardPreview) {
      activeCapsules.forEach((entry) => hidePreview(entry));
    }
  }

  function createKeycapsFragment(keys) {
    const row = document.createElement('div');
    row.className = 'keys-row';
    keys.forEach((key, idx) => {
      if (idx > 0) {
        const plus = document.createElement('span');
        plus.className = 'key-plus';
        plus.textContent = '+';
        row.appendChild(plus);
      }
      const cap = document.createElement('kbd');
      cap.className = MODIFIER_KEYS.has(key) ? 'keycap is-mod' : 'keycap';
      cap.textContent = key;
      row.appendChild(cap);
    });
    return row;
  }

  function createCheckSvg() {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('viewBox', '0 0 16 16');
    svg.setAttribute('class', 'check-icon');
    const path = document.createElementNS(ns, 'path');
    path.setAttribute('d', 'M3.2 8.4L6.6 11.6L12.8 4.8');
    path.setAttribute('class', 'check-path');
    svg.appendChild(path);
    return svg;
  }

  function removeCapsule(entry) {
    if (!entry || entry.removed) return;
    entry.removed = true;
    clearTimeout(entry.hideTimer);
    clearTimeout(entry.cleanupTimer);

    const idx = activeCapsules.indexOf(entry);
    if (idx !== -1) activeCapsules.splice(idx, 1);

    if (capsuleById.get(entry.id) === entry) {
      capsuleById.delete(entry.id);
    }

    entry.el.classList.remove('is-visible', 'is-secondary');
    entry.el.classList.add('is-leaving');
    entry.cleanupTimer = setTimeout(() => {
      entry.el.remove();
    }, 260);
  }

  function scheduleHide(entry, extraMs = 0) {
    clearTimeout(entry.hideTimer);
    const duration = Math.max(600, (config.durationMs || 1800) + extraMs);
    entry.hideTimer = setTimeout(() => removeCapsule(entry), duration);
  }

  function updateStackClasses() {
    activeCapsules.forEach((entry, index) => {
      const isLatest = index === activeCapsules.length - 1;
      entry.el.classList.toggle('is-secondary', !isLatest);
    });
  }

  function setStatusPill(entry, { text, tone = '', pending = false, check = false }) {
    if (!text) {
      if (entry.statusPill) {
        entry.statusPill.remove();
        entry.statusPill = null;
      }
      return;
    }
    if (!entry.statusPill) {
      entry.statusPill = document.createElement('span');
      entry.statusPill.className = 'status-pill';
      if (entry.repeatBadge) {
        entry.mainRow.insertBefore(entry.statusPill, entry.repeatBadge);
      } else {
        entry.mainRow.appendChild(entry.statusPill);
      }
    }
    entry.statusPill.className = `status-pill ${tone}`.trim();
    entry.statusPill.textContent = '';

    if (pending) {
      const dot = document.createElement('span');
      dot.className = 'pending-dot';
      entry.statusPill.appendChild(dot);
    } else if (check) {
      entry.statusPill.appendChild(createCheckSvg());
    }

    const labelNode = document.createElement('span');
    labelNode.textContent = text;
    entry.statusPill.appendChild(labelNode);
  }

  function setRepeatBadge(entry, repeatCount) {
    if (!config.showRepeatBadge || !repeatCount || repeatCount <= 1) {
      if (entry.repeatBadge) {
        entry.repeatBadge.remove();
        entry.repeatBadge = null;
      }
      return;
    }
    if (!entry.repeatBadge) {
      entry.repeatBadge = document.createElement('span');
      entry.repeatBadge.className = 'repeat-badge';
      entry.mainRow.appendChild(entry.repeatBadge);
    }
    entry.repeatBadge.textContent = `×${repeatCount}`;
    entry.repeatBadge.style.animation = 'none';
    void entry.repeatBadge.offsetWidth;
    entry.repeatBadge.style.animation = '';
  }

  function showPreview(entry, previewText) {
    if (!config.showClipboardPreview || !previewText) {
      hidePreview(entry);
      return;
    }
    entry.previewContent.textContent = `“${previewText}”`;
    entry.previewWrap.classList.add('is-open');
  }

  function hidePreview(entry) {
    if (!entry) return;
    entry.previewWrap.classList.remove('is-open');
    entry.previewContent.textContent = '';
  }

  function handleShortcut(payload) {
    if (!config.enabled) return;
    if (!payload || !Array.isArray(payload.keys) || payload.keys.length === 0) return;

    const { id, keys, combo, action = 'default', repeatCount = 1, expectClipboard = false } = payload;

    if (window.KeyPulseSound) {
      window.KeyPulseSound.playShortcut(action);
    }

    const latest = activeCapsules[activeCapsules.length - 1];
    const canReuseLatest = latest && !latest.removed && latest.combo === combo && repeatCount > 1;

    if (canReuseLatest) {
      if (capsuleById.get(latest.id) === latest) {
        capsuleById.delete(latest.id);
      }
      latest.id = id;
      capsuleById.set(id, latest);
      latest.action = action;

      latest.el.classList.remove('is-bouncing', 'is-confirmed');
      void latest.el.offsetWidth;
      latest.el.classList.add('is-bouncing');

      const newKeysRow = createKeycapsFragment(keys);
      latest.keysRow.replaceWith(newKeysRow);
      latest.keysRow = newKeysRow;

      hidePreview(latest);
      if (expectClipboard) {
        const meta = ACTION_META[action];
        setStatusPill(latest, { text: meta ? meta.label : '复制', pending: true });
      } else if (config.showActionLabel && ACTION_META[action]) {
        const meta = ACTION_META[action];
        setStatusPill(latest, { text: meta.label, tone: meta.tone });
      } else {
        setStatusPill(latest, { text: '' });
      }
      setRepeatBadge(latest, repeatCount);
      scheduleHide(latest);
      return;
    }

    // Create fresh capsule with optical glass layers
    const el = document.createElement('section');
    el.className = 'capsule';

    const refractLayer = document.createElement('span');
    refractLayer.className = 'glass-refract';
    refractLayer.setAttribute('aria-hidden', 'true');
    const domeLayer = document.createElement('span');
    domeLayer.className = 'glass-dome';
    domeLayer.setAttribute('aria-hidden', 'true');
    const prismLayer = document.createElement('span');
    prismLayer.className = 'glass-prism';
    prismLayer.setAttribute('aria-hidden', 'true');
    el.append(refractLayer, domeLayer, prismLayer);

    const mainRow = document.createElement('div');
    mainRow.className = 'capsule-main';

    const keysRow = createKeycapsFragment(keys);
    mainRow.appendChild(keysRow);
    el.appendChild(mainRow);

    const previewWrap = document.createElement('div');
    previewWrap.className = 'preview-wrap';
    const previewInner = document.createElement('div');
    previewInner.className = 'preview-inner';
    const previewContent = document.createElement('div');
    previewContent.className = 'preview-content';
    previewInner.appendChild(previewContent);
    previewWrap.appendChild(previewInner);
    el.appendChild(previewWrap);

    const entry = {
      id,
      combo,
      action,
      el,
      mainRow,
      keysRow,
      statusPill: null,
      repeatBadge: null,
      previewWrap,
      previewContent,
      hideTimer: null,
      cleanupTimer: null,
      removed: false,
    };

    const meta = ACTION_META[action];
    if (expectClipboard) {
      setStatusPill(entry, { text: meta ? meta.label : '复制', pending: true });
    } else if (config.showActionLabel && meta) {
      setStatusPill(entry, { text: meta.label, tone: meta.tone });
    }
    if (repeatCount > 1) {
      setRepeatBadge(entry, repeatCount);
    }

    stage.appendChild(el);
    activeCapsules.push(entry);
    capsuleById.set(id, entry);

    while (activeCapsules.length > MAX_CAPSULES) {
      removeCapsule(activeCapsules[0]);
    }
    updateStackClasses();

    requestAnimationFrame(() => {
      if (!entry.removed) {
        el.classList.add('is-visible');
      }
    });

    scheduleHide(entry);
  }

  function handleClipboardConfirmed(payload) {
    if (!payload) return;
    const entry = capsuleById.get(payload.shortcutId);
    if (!entry || entry.removed) return;

    const verb = entry.action === 'cut' ? '已剪切' : '已复制';
    const summaryText = payload.summary ? `${verb} · ${payload.summary}` : verb;

    entry.el.classList.add('is-confirmed');
    setStatusPill(entry, {
      text: summaryText,
      tone: 'tone-emerald',
      check: true,
    });

    if (payload.preview) {
      showPreview(entry, payload.preview);
    } else {
      hidePreview(entry);
    }

    if (window.KeyPulseSound) {
      window.KeyPulseSound.playCopyConfirmed();
    }

    scheduleHide(entry, 450);
  }

  function handleClipboardUnchanged(payload) {
    if (!payload) return;
    const entry = capsuleById.get(payload.shortcutId);
    if (!entry || entry.removed) return;

    entry.el.classList.remove('is-confirmed');
    hidePreview(entry);
    setStatusPill(entry, {
      text: '剪贴板未变化',
      tone: 'tone-amber',
    });

    if (window.KeyPulseSound) {
      window.KeyPulseSound.playCopyUnchanged();
    }

    scheduleHide(entry, 250);
  }

  async function init() {
    if (!window.keypulse) return;
    try {
      const initial = await window.keypulse.getConfig();
      applyConfig(initial);
    } catch (_) {}

    window.keypulse.onConfigChanged(applyConfig);
    window.keypulse.onShortcut(handleShortcut);
    window.keypulse.onClipboardConfirmed(handleClipboardConfirmed);
    window.keypulse.onClipboardUnchanged(handleClipboardUnchanged);
  }

  init();
})();
