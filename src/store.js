const fs = require('node:fs');
const path = require('node:path');
const { app } = require('electron');

const defaults = Object.freeze({
  enabled: true,
  theme: 'obsidian',
  position: 'bottom-center',
  scale: 1.0,
  opacity: 0.96,
  durationMs: 1800,
  clipboardConfirm: true,
  showClipboardPreview: true,
  soundEnabled: true,
  soundVolume: 0.35,
  soundStyle: 'soft',
  showAllKeys: false,
  launchAtLogin: false,
});

const choices = {
  theme: ['obsidian', 'porcelain', 'neon', 'minimal'],
  position: ['bottom-center', 'bottom-right', 'bottom-left', 'top-center', 'top-right'],
  soundStyle: ['soft', 'glass', 'mechanical'],
};

const ranges = {
  scale: [0.7, 1.5],
  opacity: [0.4, 1.0],
  durationMs: [600, 5000],
  soundVolume: [0, 1],
};

let config;

function configPath() {
  return path.join(app.getPath('userData'), 'config.json');
}

function validate(input, fallback) {
  const result = { ...fallback };
  if (!input || typeof input !== 'object' || Array.isArray(input)) return result;

  for (const key of Object.keys(defaults)) {
    if (!Object.hasOwn(input, key)) continue;
    const value = input[key];

    switch (typeof defaults[key]) {
      case 'boolean':
        if (typeof value === 'boolean') result[key] = value;
        break;
      case 'string':
        if (choices[key].includes(value)) result[key] = value;
        break;
      case 'number':
        if (Number.isFinite(value)) {
          const [min, max] = ranges[key];
          result[key] = Math.min(max, Math.max(min, value));
        }
        break;
    }
  }
  return result;
}

function getConfig() {
  if (!config) {
    try {
      config = validate(JSON.parse(fs.readFileSync(configPath(), 'utf8')), defaults);
    } catch {
      config = { ...defaults };
    }
  }
  return { ...config };
}

function saveConfig(next) {
  const file = configPath();
  const temporaryFile = `${file}.tmp`;
  fs.mkdirSync(path.dirname(file), { recursive: true });
  try {
    fs.writeFileSync(temporaryFile, `${JSON.stringify(next, null, 2)}\n`, 'utf8');
    fs.renameSync(temporaryFile, file);
  } catch (error) {
    try {
      fs.rmSync(temporaryFile, { force: true });
    } catch {
      // Keep the original persistence error.
    }
    throw error;
  }
  config = next;
  return { ...config };
}

function updateConfig(partial) {
  return saveConfig(validate(partial, getConfig()));
}

function resetConfig() {
  return saveConfig({ ...defaults });
}

module.exports = { getConfig, updateConfig, resetConfig };
