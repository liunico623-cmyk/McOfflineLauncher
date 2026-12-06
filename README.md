# McOfflineLauncher

一款基于 **C# (.NET 10) + 原生 WPF** 开发的现代、简洁、纯离线 **Minecraft Java 版**本地启动器。  
不联网下载、不做正版验证，只扫描本地已有文件并启动游戏，可打包为自包含单文件 `.exe` 绿色运行。

## 功能特性

- **现代原生深色界面**
  - 使用 .NET 10 原生 WPF 深色主题（`ThemeMode="Dark"`）搭配深色圆角卡片与扁平按钮，零第三方 UI 依赖。
  - 可折叠的实时日志面板，支持异步读取 stdout/stderr（UTF-8 优先并兼容旧版系统编码）、批量刷新、行数限制、一键复制、退出码提示，以及**一键打开 `latest.log` 与定位最新崩溃报告**。
  - 内置专属高清多分辨率程序图标。
- **自动环境扫描**
  - **Java 扫描与自动选择**：自动搜索 `JAVA_HOME`、`PATH`、`Program Files`（Java / Eclipse Adoptium / Zulu / Microsoft）与 `.minecraft\runtime`，显示路径、版本和位数，支持“随版本自动选择 Java”（切换游戏版本时自动匹配对应 64 位 Java），也支持手动选择或浏览指定。
  - **版本扫描**：按 `versions/<名>/<名>.json` 识别版本（不强制要求同名 `.jar`），兼容原版、Fabric、Forge、NeoForge，并自动读取（含 `inheritsFrom` 继承）所需 Java 版本，在所选 Java 不匹配时提醒。
- **完整的本地启动参数解析**
  - 标准离线 UUID（UTF-8 `OfflinePlayer:<昵称>` MD5 + UUID v3 / RFC 4122 变体，严格按字节序转换）。
  - 完整支持 `inheritsFrom` 递归合并（含循环与缺失父版本检测）、`rules` 条件求值、`libraries` 去重与 Maven 路径推导、x64 原生库（`natives`）安全解压（防路径穿越、防占用崩溃）、旧版 `virtual`/`map_to_resources` 资源处理。
  - 使用 `ProcessStartInfo.ArgumentList` 安全传参，缺失核心 jar、库或资源索引时列出具体缺失文件并中止启动。
- **Mod / 资源包 / 光影包管理**
  - 内置独立“Mod / 资源 / 光影”管理面板，自动随当前所选版本与版本隔离状态切换目录（`mods` / `resourcepacks` / `shaderpacks`）。
  - 自动读取 Mod 元数据（Fabric `fabric.mod.json`、Forge/NeoForge `mods.toml`、`mcmod.info`）与资源包 `pack.mcmeta` 说明。
  - 支持一键启用/禁用（安全重命名 `.disabled`）、搜索筛选、按钮多选或直接拖拽添加、安全删除与一键打开目录。
- **多离线账户快捷切换与启动配置**
  - 离线昵称框支持直接输入与下拉展开切换，自动记录最近使用过的 **5 个离线名称**（含当前昵称）并实时预览对应离线 UUID。
  - 根据物理内存自适应上限的 `-Xmx` 滑块（步进 512MB）。
  - 内置 **内存优化（GC 回收策略）** 预设：支持自动推荐（Java 21+ 分代 ZGC / Java 25+ 紧凑对象头 + 字符串去重，Java 8–20 经典 G1GC 调优）、手动切换 G1GC / ZGC 或关闭。
  - 支持版本隔离（`versions/<版本>` 作为独立运行目录）与 `javaw.exe` / `java.exe` 切换。
  - **进阶启动设置**：支持自定义额外 JVM 参数（支持引号分词）、自定义游戏窗口分辨率（`--width`/`--height`）、启动游戏后自动最小化启动器（异常退出时自动还原并展开日志）、**使用高性能显卡（优先独立显卡）**，以及**启动前内存优化（安全释放后台闲置工作集内存）**。
  - **跨区域/非系统盘中文路径兼容**：在非中文 Windows 代码页（如 `Cp1252`）下自动依次通过 NTFS 8.3 短路径、NTFS 目录联接（Junction）与纯 ASCII 临时镜像兜底，避免 Java 命令行与 Fabric `Knot` 加载中文路径时出现 `???` 报错。
  - 纯外置配置：配置仅保存在 exe 同目录下的 `launcher_config.json`（不向 `%APPDATA%` 写入隐藏存档，删掉该文件即可重置），单实例防重复启动。

## 系统要求

- **操作系统**：Windows 10（64 位，1607 及以上）或 Windows 11（64 位）
- **运行环境**：
  - 使用发布的自包含单文件 `McOfflineLauncher.exe`：**无需安装 .NET 运行时**
  - 需本机自行准备对应 Minecraft 版本的 **64 位 Java** 及完整的本地 `.minecraft` 文件

## 使用方法

1. 从 Releases 下载 `McOfflineLauncher.exe`（可单独放到任意有写入权限的文件夹，放在 `.minecraft` 同级目录时会自动优先识别）。
2. 双击运行，选择或确认 `.minecraft` 目录、游戏版本与 Java 运行环境。
3. 填写离线昵称、调整内存大小与内存优化模式（默认“自动推荐”），按需开启版本隔离。
4. 点击 **启动游戏** 即可，可随时展开底部 **实时日志** 查看运行输出。

## 项目结构

```text
McOfflineLauncher/
├── McOfflineLauncher/          # WPF 主程序
│   ├── Models/                 # 配置、版本 JSON、启动计划等数据模型
│   ├── Services/               # UUID、规则求值、继承合并、库/原生库解析、GC 优化、进程管理
│   └── Views/                  # 原生深色主题 WPF 界面
└── McOfflineLauncher.Tests/    # xUnit 单元测试（UUID、继承、规则、参数拼接、原生库、GC、配置）
```

## 从源码构建与发布

需要安装 **.NET 10 SDK**（Windows x64）：

```powershell
# 编译
dotnet build McOfflineLauncher\McOfflineLauncher.csproj

# 运行单元测试
dotnet test McOfflineLauncher.Tests\McOfflineLauncher.Tests.csproj

# 发布自包含单文件 exe
dotnet publish McOfflineLauncher\McOfflineLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

## 已知限制

- 纯离线模式，不提供微软正版登录，也不自动下载缺失的游戏文件或 Java。
- 仅支持 Windows x64（不支持 32 位 Windows、Win7/8 及 ARM64 原生库）。
- 若 Windows 系统非 Unicode 区域为非中文代码页（如 `Cp1252`）且将游戏放在未开启 8.3 短文件名的分区，建议使用纯英文版本文件夹名或开启系统 UTF-8 区域支持。
