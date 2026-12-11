# KeyPulse

> 超轻量 Windows 实时快捷键与剪贴板确认悬浮 HUD 工具（原生 C# + Edge WebView2，体量 ~1 MB，零 Electron / Node 依赖）。

解决 Windows 下按 `Ctrl+C` 时因为没有即时反馈而习惯性连按五六次的痛点——按下快捷键即刻弹出物理键帽动效，并实时监听 Windows `WM_CLIPBOARDUPDATE` 验证剪贴板是否真正写入成功。

## 核心特性

- **真实剪贴板写入确认**：按 `Ctrl+C` / `Ctrl+X` 后，若剪贴板真实更新，悬浮胶囊自动点亮翡翠微光、绘制动态勾选并展示 `已复制 · XX 字` / 图片尺寸 / 文件数及内容摘要；若剪贴板未变化，则温和提示「剪贴板未变化」。
- **Liquid Glass 液态玻璃主题**：内置 6 套精选主题，含参考 `liquid-glass-web` 打造的 **液态玻璃 · 晴透** 与 **液态玻璃 · 曜影**（SVG 光学折射 + 菲涅耳色散流光边框 + 拱形镜面高光，支持折射强度与圆角调节）。
- **丝滑触感与轻柔音效**：弹簧缓动动画、连按合并弹性计数（`×2`、`×3`）、内置纯 Web Audio 合成微音（轻柔气泡 / 清脆玻璃 / 机械轻轴），支持随时调节音量与静音。
- **精细控制与零干扰**：
  - 完全点击穿透、置顶、绝不抢占当前窗口焦点，多屏自动跟随光标所在显示器。
  - **9 宫格屏幕定位** + X/Y 像素偏移微调 + **快捷大小调节 / 音量调节**（设置顶部栏与托盘菜单均可直调）。
  - **15 项快捷键分类开关** + 一键预设（全开 / 仅复制剪切 / 常用编辑）+ **自定义快捷键录制屏蔽**。
- **极致轻量化**：
  - 使用 Windows 内置 `.NET Framework 4.x (csc.exe)` 与系统预装的 `Edge WebView2 Runtime`，无需安装 Electron、Node.js 或 .NET SDK。
  - 编译产物 `dist/` 总计仅约 **1 MB**（相比 Electron 方案体积减少 99.5%+）。

## 快速构建与运行

环境要求：Windows 10 / 11（系统已自带 `.NET Framework 4.x` 与 `Edge WebView2 Runtime`）。

```powershell
# 1. 克隆仓库
git clone https://github.com/wangmaosen50/KeyPulse.git
cd KeyPulse

# 2. 一键构建（自动拉取轻量 WebView2 接口 DLL 并编译 dist\KeyPulse.exe）
powershell -ExecutionPolicy Bypass -File build.ps1

# 3. 启动（无黑框常驻系统托盘）
.\dist\KeyPulse.exe
```

左键单击右下角系统托盘的脉冲图标即可打开偏好设置，右键可快速调节大小、音量、暂停或开启开机自启。

## 项目结构

```text
KeyPulse/
├── native/
│   └── KeyPulse.cs          # 原生 C# 主程序（WH_KEYBOARD_LL + 剪贴板监听 + WebView2 透明悬浮窗 + 托盘）
├── src/
│   ├── bridge.js            # WebView2 JS 通信桥
│   ├── hud/                 # 悬浮胶囊 UI、Liquid Glass SVG 折射与 Web Audio 音效引擎
│   └── settings/            # 三栏偏好设置界面
├── build.ps1                # 零外部 SDK 依赖一键编译脚本
└── LICENSE
```

## License

MIT
