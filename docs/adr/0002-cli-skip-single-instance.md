# CLI 命令模式跳过单实例检查

应用是单实例（Mutex `DesktopLayoutManager.SingleInstance`），GUI 常驻托盘时新实例启动即退出。决策：`--capture`/`--restore` 命令行模式在单实例检查**之前**执行并退出——CLI 不初始化 UI，capture 只读注册表/桌面视图，restore 只写图标位置（不改变显示拓扑，守护不在拓扑变化时不动作），与 GUI 实例并行安全。考虑过 CLI 检测到 GUI 在跑就退出报错，但自动化场景（脚本/计划任务）要求无人值守，且并行无共享写状态，故不设互斥。
