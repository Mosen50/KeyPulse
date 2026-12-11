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
