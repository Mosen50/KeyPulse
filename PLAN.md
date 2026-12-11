# KeyPulse — Windows 实时快捷键反馈悬浮工具

## 目标
解决 Windows 下按 `Ctrl+C` 等快捷键时缺少即时反馈、导致反复连按的痛点。提供一个轻量、无焦点抢占、点击穿透、动效丝滑且有真实剪贴板确认反馈的悬浮 HUD 工具。

## 技术架构
- **底层钩子 (`native/KeyHook.cs` -> `native/KeyHook.exe`)**：零依赖 C# (.NET Framework 4.x `csc.exe` 编译)，使用 `WH_KEYBOARD_LL` 捕获全局快捷键，并用 `AddClipboardFormatListener` (`WM_CLIPBOARDUPDATE`) 监听真实剪贴板变更（文本字数/摘要、图片尺寸、文件数量），以 UTF-8 NDJSON 输出到 stdout，父进程 stdin 关闭时自动退出。
- **桌面壳与后台管理 (`src/main.js`, `src/preload.js`, `src/store.js`)**：Electron 无边框透明点击穿透置顶窗口 + 系统托盘 + 持久化配置 + 开机自启 + 实时设置预览。
- **视觉动效、音效与设置界面 (`src/hud/*`, `src/settings/*`)**：由主 Agent (Gemini 4 Neon) 亲自打磨。包含物理键帽质感、弹簧缓动动画、`Ctrl+C` 真实复制成功的翡翠微光与勾选动画、连按计数弹性徽章、4 套精选主题与 Web Audio 轻柔合成音效。

## 任务分工与文件边界
1. **Codex (`gpt-6.2-sol high`) — 模块 A（底层钩子）**：
   - 仅修改：`native/KeyHook.cs`, `native/build.ps1`
2. **Codex (`gpt-6.2-sol high`) — 模块 B（Electron 主进程与托盘）**：
   - 仅修改：`package.json`, `src/main.js`, `src/preload.js`, `src/store.js`, `KeyPulse.vbs`, `start.bat`
3. **Gemini 4 Neon（主 Agent）— 模块 C（审美、HUD 动效、音效与设置页）**：
   - 仅修改：`src/hud/index.html`, `src/hud/hud.css`, `src/hud/hud.js`, `src/hud/sound.js`, `src/settings/index.html`, `src/settings/settings.css`, `src/settings/settings.js`
4. **跨家审代码与联调验收**：
   - 主 Agent 审查模块 A/B 并编译运行验证；Codex 只读审查模块 C 的边界与内存泄漏风险。

## IPC 与 NDJSON 协议契约

### 1. `KeyHook.exe` -> `stdout` (NDJSON)
每行一个 JSON 对象：
- 快捷键事件：
  `{"type":"shortcut","keys":["Ctrl","C"],"combo":"Ctrl+C","action":"copy","timestamp":1730000000000,"isRepeat":false}`
  - `keys`: 按顺序排列的展示键名数组，修饰键顺序固定为 `["Ctrl","Shift","Alt","Win"]`，主键为可读名称（如 `"C"`, `"V"`, `"Z"`, `"Enter"`, `"Space"`, `"Tab"`, `"Esc"`, `"Backspace"`, `"Delete"`, `"PrtSc"`, `"F1"`..`"F12"`, `"↑"`, `"↓"`, `"←"`, `"→"`, `"+"`, `"-"`, `","`, `"."`, `"/"` 等）。
  - `action`: 语义标签，识别常见操作：`"copy"` (`Ctrl+C`), `"cut"` (`Ctrl+X`), `"paste"` (`Ctrl+V`), `"undo"` (`Ctrl+Z`), `"redo"` (`Ctrl+Y`/`Ctrl+Shift+Z`), `"save"` (`Ctrl+S`/`Ctrl+Shift+S`), `"select_all"` (`Ctrl+A`), `"find"` (`Ctrl+F`), `"close"` (`Ctrl+W`/`Alt+F4`), `"screenshot"` (`Win+Shift+S`/`PrtSc`), `"clipboard_history"` (`Win+V`), `"switch_app"` (`Alt+Tab`), `"lock"` (`Win+L`), `"default"` (其他)。
  - 默认只上报「快捷键」（至少含一个修饰键 Ctrl/Alt/Win，或功能键 F1-F12 / PrtSc / Pause / Insert）；若启动参数带 `--all-keys` 则也上报单键。
- 剪贴板更新事件：
  `{"type":"clipboard","kind":"text","summary":"24 字","preview":"hello world...","timestamp":1730000000050}`
  - `kind`: `"text"` | `"image"` | `"files"` | `"other"`
  - `summary`: 简短中文摘要，如 `"24 字"`、`"1920×1080 图片"`、`"3 个文件"`、`"已更新"`
  - `preview`: 文本类型时取前 28 个字符（去除换行、压缩空白），其余为空字符串 `""`。
- 就绪事件：
  `{"type":"ready","pid":12345}`

### 2. Electron Main <-> Renderer (`preload.js` -> `window.keypulse`)
- HUD 监听事件：
  - `window.keypulse.onShortcut(cb)` -> `{ id, keys, combo, action, repeatCount, timestamp, expectClipboard }`
  - `window.keypulse.onClipboardConfirmed(cb)` -> `{ shortcutId, kind, summary, preview, timestamp }`
  - `window.keypulse.onClipboardUnchanged(cb)` -> `{ shortcutId }`
  - `window.keypulse.onConfigChanged(cb)` -> `config` 对象
- Settings 与控制调用：
  - `window.keypulse.getConfig()` -> `Promise<config>`
  - `window.keypulse.updateConfig(partial)` -> `Promise<config>`
  - `window.keypulse.testShortcut(kind)` -> `void` (`'copy'` | `'save'` | `'undo'` | `'combo'`)
  - `window.keypulse.resetConfig()` -> `Promise<config>`

### 3. Config 结构 (`src/store.js`)
```json
{
  "enabled": true,
  "theme": "obsidian",
  "position": "bottom-center",
  "scale": 1.0,
  "opacity": 0.96,
  "durationMs": 1800,
  "clipboardConfirm": true,
  "showClipboardPreview": true,
  "soundEnabled": true,
  "soundVolume": 0.35,
  "soundStyle": "soft",
  "showAllKeys": false,
  "launchAtLogin": false
}
```
- `theme`: `"obsidian"` | `"porcelain"` | `"neon"` | `"minimal"`
- `position`: `"bottom-center"` | `"bottom-right"` | `"bottom-left"` | `"top-center"` | `"top-right"`
- `soundStyle`: `"soft"` | `"glass"` | `"mechanical"`

---

## V2 升级需求（快捷键开关 + 精细外观/位置 + Liquid Glass 液态玻璃）

### 扩展 Config 结构 (`src/store.js`)
在原有字段基础上新增并兼容旧配置自动合并默认值：
```json
{
  "enabled": true,
  "theme": "obsidian",
  "position": "bottom-center",
  "offsetX": 0,
  "offsetY": 0,
  "scale": 1.0,
  "opacity": 0.96,
  "borderRadius": 20,
  "glassIntensity": 0.8,
  "density": "comfortable",
  "showActionLabel": true,
  "showRepeatBadge": true,
  "durationMs": 1800,
  "clipboardConfirm": true,
  "showClipboardPreview": true,
  "soundEnabled": true,
  "soundVolume": 0.35,
  "soundStyle": "soft",
  "showAllKeys": false,
  "launchAtLogin": false,
  "shortcutFilters": {
    "copy": true,
    "cut": true,
    "paste": true,
    "undo": true,
    "redo": true,
    "save": true,
    "select_all": true,
    "find": true,
    "close": true,
    "screenshot": true,
    "clipboard_history": true,
    "switch_app": true,
    "lock": true,
    "function_keys": true,
    "other_combos": true
  },
  "ignoredCombos": []
}
```

### 字段校验范围
- `theme`: `'obsidian'` | `'porcelain'` | `'neon'` | `'minimal'` | `'liquid-glass'` | `'liquid-glass-dark'`
- `position`: 9 宫格：`'top-left'` | `'top-center'` | `'top-right'` | `'center-left'` | `'center'` | `'center-right'` | `'bottom-left'` | `'bottom-center'` | `'bottom-right'`
- `offsetX`: 整数 `-400` ~ `400`
- `offsetY`: 整数 `-400` ~ `400`
- `borderRadius`: 整数 `10` ~ `28`
- `glassIntensity`: 浮点 `0.2` ~ `1.0`
- `density`: `'compact'` | `'comfortable'` | `'spacious'`
- `showActionLabel`: boolean
- `showRepeatBadge`: boolean
- `shortcutFilters`: 对象，保留上述 15 个布尔键，支持部分更新（`updateConfig({ shortcutFilters: { paste: false } })` 需深度合并而非覆盖丢失其余键！）
- `ignoredCombos`: 字符串数组，最多 64 项，每项去除首尾空白、非空、去重（按小写去重保留原大小写）

### 快捷键过滤规则 (`src/main.js`)
1. 若 `event.combo`（忽略大小写）命中 `config.ignoredCombos`，直接忽略。
2. 若 `event.action` 属于 `shortcutFilters` 中 13 个具名动作之一（`copy`..`lock`），仅当 `config.shortcutFilters[event.action] === true` 时显示。
3. 否则若 `event.keys.length === 1`：
   - 若为功能/特殊键（`/^F([1-9]|1[0-2])$/` 或 `PrtSc`/`Pause`/`Insert`），检查 `config.shortcutFilters.function_keys`。
   - 否则为普通单键（由 `showAllKeys` 控制），允许显示。
4. 否则（其他多键组合），检查 `config.shortcutFilters.other_combos`。

### 位置计算规则 (`src/main.js`)
- 支持 9 宫格（`top`/`center`/`bottom` × `left`/`center`/`right`，以及简写 `'center'` 等价于 `'center-center'`）。
- 在基准坐标上叠加 `offsetX`（向右为正）与 `offsetY`（向下为正），并 clamp 在 `workArea` 范围内，确保不超出屏幕。
- 设置窗口默认宽高调整为 `520×700`（带最小尺寸 `460×560`，允许微调大小），更好地容纳 3 分栏设置界面。
