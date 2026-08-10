# DesktopLayoutManager — 桌面图标布局守护

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

<p align="center">
  <img src="assets/app-icon.png" width="320" alt="DesktopLayoutManager 图标"/>
</p>

## 开发背景

我遇到了一个很恼人的问题：**Win+P 投影模式切换后桌面图标布局乱掉**——扩展、复制、仅电脑屏幕、仅第二屏幕之间，图标排列各不相同，反复手动整理。

我花了一整天排查，结论是：桌面图标位置不是普通注册表值，而是 Explorer 根据显示器拓扑、工作区尺寸、缩放和图标网格，选择/写入**多套 `IconLayouts` 二进制缓存**（注册表 `Bags\1\Desktop`）；切换模式后 Explorer 会重新排布图标，**关闭"自动排列"也无法阻止**——实测仅第二屏幕模式就有 83/87 个图标移位。

唯一的可靠解法是**保存图标名称+坐标，在显示模式切换后恢复**。于是我把这个方案做成了**常驻守护的桌面应用**：切换显示模式后自动把图标恢复到原位置，并扩展了图标显隐管理、布局编辑、备份/清理等能力。

## 功能

- **布局快照**：保存图标名称+坐标、屏幕拓扑、视图状态、`IconLayouts` 原始字节；按拓扑签名自动匹配
- **自动守护**：监听显示拓扑变化（`WM_DISPLAYCHANGE` + 轮询），稳定窗口后按网格优先匹配快照并恢复；匹配质量不达标仅通知不误动
- **恢复与回滚**：恢复前自动存撤销快照，托盘/页面一键回滚
- **布局编辑**：载入 `IconLayouts` 二进制 → 画布所见即所得编辑（拖拽/交换/改名/增删）→「应用到桌面」才写桌面；0 编辑应用幂等；PIDL 定位对改名免疫
- **图标显隐与分组**：批量隐藏/显示（`attrib ±h` + ItemPos 位置保护 + 桌面刷新）、按组批量操作
- **托盘**：采集/恢复/撤销、切换显示模式、隐藏全部/显示全部/按组隐藏、守护开关
- **命令行**：`--capture <json>` / `--restore <json>`（无人值守自动化）
- **备份/清理/导出**：恢复前备份、显示缓存重置（`--clean-display-cache`）、导出文档兼容格式（desktop-icon-layout.json 等）

## 快速开始

```bash
# 构建（Windows 10 19041+，.NET 10 SDK）
dotnet build DesktopLayoutManager.slnx

# 运行（常驻托盘）
src/DesktopLayoutManager.App/bin/Debug/net10.0-windows10.0.19041.0/win-x64/DesktopLayoutManager.App.exe

# 命令行捕获/恢复
DesktopLayoutManager.App.exe --capture 切换前备份.json
DesktopLayoutManager.App.exe --restore 切换前备份.json
```

## 使用

| 入口 | 说明 |
|---|---|
| 概览 | 守护状态、最近事件、采集/恢复/撤销、切换显示模式 |
| 快照 | 快照列表、画布预览（拖拽即改桌面，可撤销）、导出文档格式、截图对照 |
| 守护 | 守护参数（保存立即重启生效）、事件历史 |
| 布局编辑 | 载入 `IconLayouts` → 画布编辑 → 应用到桌面 / 存档到注册表 |
| 图标管理 | 桌面图标显隐（含隐藏状态检测）、分组管理、批量操作 |
| 设置 | 主题、启动时自动运行守护、开机自启 |

## 技术要点

- **快照**：JSON（Layout + Screens + Topology + ViewState + IconLayoutsBytes），字段兼容文档格式 desktop-icon-layout.json
- **匹配**：显示模式覆盖 > 网格相同 > 拓扑签名（屏幕数+边界+主屏索引+DPI）
- **守护**：拓扑变化 → 稳定窗口（图标数连续稳定 N 次采样）→ 匹配质量保护（≥80% 匹配且偏差 ≤20%）→ 恢复
- **PIDL 应用**：`ShellWindows → IShellBrowser → IFolderView.SelectAndPositionItems`（布局编辑页）
- **图标提取**（多方法结合）：`.url` 解析 IconFile 帧（32bpp/8bpp 索引色 + AND 掩码）→ `IShellItemImageFactory.GetImage`（.lnk/CLSID）→ 回退 `SHGetFileInfo` + DrawIconEx；像素级保留 alpha
- **显隐**：文件属性是唯一事实源（快照/守护不记录隐藏）；隐藏前 ItemPos 快照、显示后写回
- **单实例**：GUI 常驻托盘（Mutex）；CLI 命令模式跳过单实例（见 `docs/adr/0002`）

## 文档

- `CONTEXT.md` — 领域术语表
- `docs/iconlayouts-format.md` — `IconLayouts` 二进制格式
- `docs/adr/` — 架构决策记录（显隐事实源、CLI 跳过单实例）
- `assets/` — 应用图标与展示图
- `samples/`（本地保留，不入库）— 样本数据
- `tools/` — 开发/验证脚本

## 测试

```bash
dotnet test tests/DesktopLayoutManager.Tests
```
