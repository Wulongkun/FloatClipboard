<div align="center">

# 🖥️ FloatClipboard

**悬浮剪贴板** — 一个悬浮、半透明、高颜值的 Windows 剪贴板历史管理器

![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![.NET](https://img.shields.io/badge/.NET-6.0-512BD4)
![Language](https://img.shields.io/badge/language-C%23-239120)
![UI](https://img.shields.io/badge/UI-WinForms-6E4EDE)

[功能特性](#-功能特性) · [快速开始](#-快速开始) · [使用说明](#-使用说明) · [数据存储](#-数据存储) · [项目结构](#-项目结构)

</div>

---

## ✨ 功能特性

- 📋 **剪贴板历史记录**：自动捕获文本、图片以及复制的文件/文件夹，最多保留 60 条，重复内容自动去重并置顶
- 🪟 **悬浮毛玻璃界面**：Acrylic 亚克力模糊背景、Win11 圆角窗口、始终置顶，且不会抢占当前窗口焦点
- ⚡ **单击即粘贴**：点击任意条目即可写回剪贴板，并自动向当前窗口发送 `Ctrl+V` 完成粘贴
- ⌨️ **全局快捷键**：`Ctrl+1` ~ `Ctrl+9` 一键粘贴前 9 条记录，无需切换窗口
- 🖼️ **图片悬停预览**：鼠标悬停在图片或图片文件条目上时，窗口旁自动弹出大图预览
- 🔀 **拖拽排序**：拖动条目调整历史顺序，带有实时跟随鼠标的拖拽残影
- 🗂️ **托盘常驻**：关闭按钮仅隐藏到系统托盘，后台持续监听剪贴板
- 💾 **本地持久化**：历史记录、图片与窗口位置自动保存，重启不丢失
- 📐 **高 DPI 适配**：PerMonitorV2，多显示器与不同缩放比例下显示清晰
- 🌙 **暗色菜单风格**：右键菜单和托盘菜单均为统一的暗色亚克力风格

## 🚀 快速开始

### 环境要求

- Windows 10 / Windows 11
- [.NET 6 SDK](https://dotnet.microsoft.com/download/dotnet/6.0)（构建与运行）

### 克隆与运行

```powershell
git clone https://github.com/Wulongkun/FloatClipboard.git
cd FloatClipboard
dotnet run
```

### 构建发布

```powershell
dotnet publish -c Release
```

发布产物位于 `bin/Release/net6.0-windows/`。

## 🎮 使用说明

| 操作 | 功能 |
| --- | --- |
| 左键单击条目 | 复制到剪贴板并自动向当前窗口发送 `Ctrl+V` 粘贴 |
| `Ctrl+1` ~ `Ctrl+9` | 全局热键，粘贴对应序号的历史条目 |
| 鼠标悬停图片条目 | 在窗口旁弹出大图预览 |
| 右键单击条目 | 复制到剪贴板（不粘贴） / 删除 |
| 条目右侧 `✕` | 删除单条记录 |
| 按住条目拖动 | 调整条目顺序 |
| 顶部「清空」按钮 | 清空全部历史记录 |
| 拖动标题栏 | 移动窗口，位置自动保存 |
| 窗口关闭按钮 `✕` | 隐藏到系统托盘，程序继续在后台监听 |
| 左键单击托盘图标 | 显示 / 隐藏窗口 |
| 右键单击托盘图标 | 显示 / 隐藏、清空记录、退出 |

> 提示：`Ctrl+1` ~ `Ctrl+9` 会注册为全局热键，可能与浏览器切换标签页等快捷键冲突。

## 📦 数据存储

所有数据均保存在本地 `%APPDATA%\FloatClipboard\` 目录下：

- `data.json`：剪贴板历史记录与窗口位置
- `images\`：剪贴板中的图片（PNG 文件）

## 🛠️ 技术栈

- **语言**：C#
- **框架**：.NET 6 / Windows Forms
- **系统集成**：Win32 API — `AddClipboardFormatListener`、`RegisterHotKey`、`SendInput`、`SetWindowCompositionAttribute`、`DwmSetWindowAttribute`
- **序列化**：`System.Text.Json`

## 📂 项目结构

```text
FloatClipboard/
├─ MainForm.cs          # 主窗口：剪贴板监听、列表绘制、交互与持久化
├─ GlassEffects.cs      # Acrylic 亚克力模糊背景
├─ GlassButton.cs       # 毛玻璃风格的标题栏按钮
├─ DarkContextMenu.cs   # 暗色右键菜单与托盘菜单渲染
├─ ImagePreviewForm.cs  # 悬停图片预览窗口
├─ DragGhostForm.cs     # 拖拽排序时的悬浮残影
└─ FloatClipboard.csproj
```

## 🤝 参与贡献

欢迎提交 Issue 或 Pull Request 来改进这个项目。
