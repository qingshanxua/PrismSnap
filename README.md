<div align="center">

# 棱镜截图 · PrismSnap

**全能现代截屏、长图拼接、矢量标注、离线 OCR 与录屏剪辑工作台（Windows 完整版 + macOS `.NET 10` 适配版）**  
**All-in-One Modern Screenshot, Scrolling Capture, Vector Editor, Offline OCR & Screen Recording Suite (Windows Full + macOS `.NET 10` Edition)**

[![Release](https://img.shields.io/github/v/release/qingshanxua/PrismSnap?style=flat-square&color=10b981)](https://github.com/qingshanxua/PrismSnap/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20macOS%20arm64%2Fx64-0ea5e9?style=flat-square)](#安装与下载--download--installation)
[![Stack](https://img.shields.io/badge/Tech-.NET%2010%20%7C%20WPF%20%2B%20Avalonia%2011-8b5cf6?style=flat-square)](#技术架构--architecture)
[![License](https://img.shields.io/badge/License-PolyForm%20Noncommercial%201.0.0-f59e0b?style=flat-square)](./LICENSE)

[下载最新版本 / Download Latest](https://github.com/qingshanxua/PrismSnap/releases/latest) · [核心特性 / Features](#核心特性--key-features) · [macOS 适配版 / macOS Edition](#macos-适配版--macos-edition) · [源码构建 / Build from Source](#源码构建--build-from-source) · [许可协议 / License](#开源协议--license)

</div>

---

## 界面预览 / Preview

<div align="center">
  <img src="docs/screenshots/prismsnap-toolbar.png" alt="PrismSnap Floating Control Bar" width="76%" />
  <br />
  <sub>展开态悬浮控制条：全模式截屏、离线识字、贴图、录屏、PDF 与屏幕辅助工具一触即达 / Floating capture dock with instant access to all capture modes, OCR, pinning, recording, and screen utilities.</sub>
  <br /><br />
  <img src="docs/screenshots/prismsnap-editor.png" alt="PrismSnap Multi-Workspace Vector Editor" width="95%" />
  <br />
  <sub>多工作区 + 多标签矢量标注编辑器（支持 80 步撤销与 16+ 矢量标注工具）/ Multi-workspace tabbed vector editor with 80-step undo history and 16+ annotation tools.</sub>
  <br /><br />
  <img src="docs/screenshots/prismsnap-ocr.png" alt="PrismSnap Offline OCR with Source Highlighting" width="88%" />
  <br />
  <sub>本地离线 OCR 识别与原图关键词双向高亮定位 / Offline OCR studio with interactive source-to-text highlighting.</sub>
  <br /><br />
  <img src="docs/screenshots/prismsnap-compare.png" alt="PrismSnap Pixel Difference Comparison" width="88%" />
  <br />
  <sub>滑动对照像素差异比对面板（支持差异统计与报告导出）/ Interactive split-slider pixel difference analyzer with quantitative diff reports.</sub>
</div>

---

## 核心特性 / Key Features

### Windows 完整版 (`src/PrismSnap.Windows`)
- **全场景截屏与长图拼接 / Comprehensive Capture & Scrolling Stitch**
  - 支持区域框选与像素微调、控件/窗口识别、多窗口透明合成、自由手绘、定宽预设、延迟与定时连拍计划、自动与手动滚动长截图。
  - Region capture with fine nudge, control/window detection, multi-window alpha compositing, freehand, fixed-size presets, scheduled series capture, and auto/manual scrolling stitch.
- **多工作区矢量编辑器 / Multi-Workspace Vector Studio**
  - 多工作区 + 多标签页、80 步撤销重做、16+ 矢量标注（含弧形文字、富文本分段样式、气泡序号、仿制图章、模糊/马赛克、撕边与自定义水印）、像素差异比对、相机 RAW 导入、多页 TIFF/ICO/GIF/WebP、批处理、拼图、多页 PDF 打印预览、WIA 扫描与 FTPS/Office/邮件草稿分享；自有 `.prism`/`.psvideo` 工程格式并支持实验性 `.fsc`/`.fscx` 互通。
  - Multi-workspace tabs, 80-step history, 16+ vector tools (curved text, rich text spans, clone stamp, mosaic, torn edges, watermarks), pixel diff, camera RAW import, batch/collage/PDF export, WIA scanning, plus `.prism`/`.psvideo` projects and experimental `.fsc`/`.fscx` interop.
- **本地离线 OCR 与置顶贴图工具集 / Offline OCR, Pinning & Screen Instruments**
  - 基于 Windows 原生 WinRT OCR 离线识别（支持长图智能分块与原文联动高亮定位，零云端上传）；内置屏幕置顶贴图、取色器、放大镜、标尺、量角器、十字线与视觉聚焦遮罩。
  - Local WinRT OCR with long-image tiling and synchronized highlighting; pinned overlays, color picker, magnifier, ruler, protractor, crosshair, and spotlight focus.
- **录屏与非线性时间轴剪辑 / Screen Recorder & Timeline Editor**
  - 支持 WASAPI 系统/麦克风混音、DirectShow 摄像头画中画、录制中局部平滑缩放、异常中断片段恢复及 MP4/WMV/GIF/MP3/M4A 导出（需本机 `ffmpeg`，自动按程序目录 / `tools/` / `PATH` / 自定义目录发现）。
  - WASAPI audio capture, DirectShow webcam PiP, live zoom during recording, crash-safe segment recovery, and MP4/WMV/GIF/MP3/M4A export via local `ffmpeg`.

### macOS 适配版 (`src/PrismSnap.Mac`)
- **原生 `.NET 10` + `Avalonia 11` + `SkiaSharp` 打造 / Native `.NET 10` + `Avalonia 11` + `SkiaSharp`**
  - 集成 macOS 原生 `screencapture`（区域 `-i`、窗口 `-i -w`、全屏、延时 `-T`）、SkiaSharp 矢量标注编辑器（矩形/箭头/画笔/马赛克/模糊/文字、多步撤销重做、PNG/JPG 导出及 `osascript` 剪贴板图像复制）、`Topmost` 置顶贴图窗（滚轮缩放+透明度调节）、FFmpeg `avfoundation` 录屏（MP4/GIF）及深/浅双主题与中英双语界面。
  - Native macOS `screencapture` integration, SkiaSharp annotation editor with undo/redo and clipboard image copy, always-on-top pinning window with zoom/opacity, FFmpeg `avfoundation` screen recording, dark/light themes, and bilingual UI.

---

## 安装与下载 / Download & Installation

前往 [**GitHub Releases**](https://github.com/qingshanxua/PrismSnap/releases/latest) 下载（全部由 GitHub Actions `.NET 10 SDK` 自动构建并附 `SHA256SUMS.txt`）：  
Download automated `.NET 10` builds with `SHA256SUMS.txt` from [**GitHub Releases**](https://github.com/qingshanxua/PrismSnap/releases/latest):

| 平台 / Platform | 发行包 / Artifact | 说明 / Notes |
|---|---|---|
| **Windows x64** | `PrismSnap-v*-win-x64-portable.zip` | 单文件自包含绿色便携版（内置运行时，解压即用）/ Self-contained single-file portable edition |
| **Windows x64** | `PrismSnap-v*-win-x64-lite.zip` | 精简框架依赖版（需本机已装 `.NET 10 Desktop Runtime`）/ Lightweight framework-dependent build |
| **macOS Apple Silicon** | `PrismSnap-v*-macos-arm64.zip` | 内含 `PrismSnap.app`（M1/M2/M3/M4 原生）/ Native Apple Silicon `PrismSnap.app` |
| **macOS Intel** | `PrismSnap-v*-macos-x64.zip` | 内含 `PrismSnap.app`（Intel x64）/ Native Intel `PrismSnap.app` |

> **macOS 权限提示 / macOS Note**：未签名应用首次启动如遇 Gatekeeper 拦截，请执行 `xattr -cr /Applications/PrismSnap.app`，并在「系统设置 → 隐私与安全性 → 屏幕与系统音频录制」中授予 PrismSnap 权限。  
> **便携模式提示 / Portable Mode**：在 Windows 程序同目录放置空白文件 `PrismSnap.portable`，配置与缓存将全部保存在同目录 `Data/` 中，完全不写系统盘。

---

## 技术架构 / Architecture

```text
PrismSnap/
├── src/
│   ├── PrismSnap.Windows/   # .NET 10 WPF + WinForms + WinRT OCR + NAudio.Wasapi + Magick.NET
│   └── PrismSnap.Mac/       # .NET 10 + Avalonia 11.2 + SkiaSharp (macOS arm64 & x64)
├── tests/                   # 独立自动化单元测试套件（captest / ftps / sheet / ExplorerProof / RecTest）
├── scripts/package-macos.sh # macOS .app Bundle 封装脚本
└── .github/workflows/release.yml
```

---

## 源码构建 / Build from Source

要求 / Prerequisites：**.NET 10 SDK**（本地仅装 `.NET 9 SDK` 时可追加 `-p:PrismNet9=true` 交叉验证编译与单测）

```powershell
git clone https://github.com/qingshanxua/PrismSnap.git
cd PrismSnap

# Windows 完整版发布（便携自包含）/ Publish Windows portable single-file build
./src/PrismSnap.Windows/Publish.ps1 -Portable -OutputFolder ./out/win-portable

# 运行 Windows 核心测试套件 / Run Windows unit tests
dotnet run --project tests/captest/captest.csproj -c Release
```

```bash
# macOS 构建并封装 PrismSnap.app / Build & bundle PrismSnap.app on macOS
chmod +x scripts/package-macos.sh
./scripts/package-macos.sh osx-arm64 v2.0.0 ./out
```

---

## 开源协议 / License

本项目采用 **[PolyForm Noncommercial License 1.0.0](./LICENSE)**（`SPDX: PolyForm-Noncommercial-1.0.0`）发布。  
- ✅ 允许个人学习、研究与**非商业用途**下的免费使用、修改与分发。  
- ❌ **严禁任何商业用途**。

Licensed under the **[PolyForm Noncommercial License 1.0.0](./LICENSE)**. Free for personal and **noncommercial** use; **commercial use is strictly prohibited**.

---

## 作者开源桌面工具矩阵 / More Desktop Tools by [@qingshanxua](https://github.com/qingshanxua)

| 项目 / Project | 定位 / Category | 平台 / Platforms | 技术栈 / Stack |
|---|---|---|---|
| [**Lumina**](https://github.com/qingshanxua/Lumina) | 画廊级视觉资产库与极速看图器 / Visual Asset Manager & Viewer | Win / macOS / Linux | Electron + React 19 + Three.js |
| [**Strata (盘序)**](https://github.com/qingshanxua/Strata) | 纯 Rust 磁盘分区管理与数据恢复工作台 / Pure Rust Disk & Recovery Suite | Win (Core: Cross-Platform) | Rust (Edition 2024) + egui |
| [**PrismSnap (棱镜截图)**](https://github.com/qingshanxua/PrismSnap) | 全能截屏、长图拼接、离线 OCR 与录屏剪辑 / Screenshot, OCR & Recorder | Windows + macOS | .NET 10 + WPF / Avalonia |
| [**NeoArc**](https://github.com/qingshanxua/NeoArc) | 现代双主题多格式归档压缩管理器 / Modern Multi-Format Archive Studio | Windows | .NET 9 + WPF |
| [**BoltDL**](https://github.com/qingshanxua/BoltDL) | 零依赖多线程分段与 HLS 极速下载器 / Zero-Dep Multi-Thread & HLS Downloader | Windows + MV3 Ext | .NET 9 + WinForms |
