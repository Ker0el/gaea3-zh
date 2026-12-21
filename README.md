# 星空汉化 · Gaea 3 中文化

面向 Windows 版 **QuadSpinner Gaea 3** 的运行时注入汉化补丁（已在 **3.0.0.3000** 实测）。
不修改 Gaea 本体文件，只在显示层把英文界面文案替换为中文，随时可切回英文或完全卸载。

> English: a runtime display-layer Chinese localization patch for QuadSpinner Gaea 3 on Windows.
> Original files are never modified; the launcher starts Gaea with a .NET startup hook.

下载：[Releases](https://github.com/Ker0el/gaea3-zh/releases)。

> 本补丁只包含汉化文件，**不含 Gaea 3 本体**，也不包含任何破解或授权文件。请先自行安装 Gaea 3。

## 安装

1. 完全退出 Gaea。
2. 运行 `Gaea3-zh-CN-Setup_v1.0.0.exe`，按提示下一步。
3. 向导会自动寻找 Gaea 3 的安装目录
   （依次查 `%LOCALAPPDATA%\Programs\QuadSpinner`、卸载注册表项、`Program Files` 与各固定磁盘两层浅扫，只接受主版本 3 的目录），
   找不到时会显示目录页，手动选到 `Gaea.exe` 所在那一层即可。
4. 安装时会把原版 `Gaea.exe` 备份为 `Gaea.real.exe`，之后启动方式不变。

## 使用

- 启动方式和原版完全一样，双击原来的快捷方式、开始菜单或任务栏图标即可，界面就是中文。
- 菜单栏右侧有 **「中/EN（Caps键）」** 开关，也可以按 **Caps Lock（大写键）** 切换中英文，选择会被记住。
- 菜单栏的 **「星空汉化」** 可跳转到 B 站主页：<https://space.bilibili.com/177308205>。

## 覆盖范围

- 菜单栏、右键菜单、工具栏、节点面板、工具箱、属性面板、选项窗口、状态栏、提示 tooltip。
- 节点说明（`Help.json`）与节点属性提示、命令面板、各类对话框、原生文件对话框标题/按钮。
- 运行时动态拼接文本：通过格式模板（`{0}` / `{0:fmt}`，如 `Real scale {0}m/px\nHeight-Scale Ratio: {1}`、`Undo: {0}`）翻译。
- 词典共 **8793 条**（旧 Gaea 2 词条 + Gaea 3 新增 `13_g3_nodes` / `14_g3_help` / `15_g3_ui` / `16_g3_dynamic`），格式模板 **105 条**。
- 核心汉化与署名相关方法使用 VMProtect Ultimate v3.12 做了 mutation / virtualization / ultra 保护。

## 卸载

控制面板 → 程序和功能 → 卸载「星空汉化 · Gaea 3 中文化」。
卸载会自动把 `Gaea.real.exe` 还原为 `Gaea.exe`，并删除 `GaeaZh-dict`，Gaea 本体不受影响。

## 已知限制

- 补丁是显示层翻译：极少数由 Gaea 运行时临时拼接、未进词典/未命中模板的文本可能仍为英文。
- 受保护后的 `GaeaZh.dll` 内嵌虚拟机代码，体积约 7.5 MB；部分杀毒软件可能对加壳程序误报。
- VMProtect 只能提高修改门槛，无法保证绝对不可破解。

## 源码结构

```
StartupHook.cs                 启动钩子主体（词典加载、格式模板、WPF 可视化树翻译、菜单/快捷键/署名 UI）
ZombieWindowGuard.cs           僵尸窗口防护（反射调用 0Harmony，避免受保护 DLL 在启动钩子前解析依赖）
NativeDialogWatcher.cs         原生窗口探测
GaeaZh.csproj                  钩子工程（net8.0-windows，WPF）
Properties/AssemblyInfo.cs     程序集信息
installer/installer.iss        Inno Setup 安装包脚本（Gaea 3 中文化 v1.0.0）
installer/readme_preview.txt   安装向导说明页
installer/payload/             安装包载荷：启动器、受保护钩子、原生挂钩、词典、说明
installer/payload/GaeaZh-dict/ 词条文件（英文<TAB>中文）
```

运行时结构：`Gaea.exe`（启动器）设置 `DOTNET_STARTUP_HOOKS=<目录>\GaeaZh.dll` 与
`GAEAZH_DICT=<目录>\GaeaZh-dict` 后拉起 `Gaea.real.exe`；`GaeaZh.dll` 通过公开的
`StartupHook.Initialize()` 被 .NET 运行时加载，遍历 WPF 可视化树/逻辑树翻译控件文本，
并通过 `GaeaZhNative.dll` 挂钩原生对话框。

## 构建

环境：Windows、.NET 8 SDK（`dotnet`）、Inno Setup 6（`ISCC.exe`）、VMProtect Ultimate v3.12（可选，重新加壳用）。

```powershell
# 1. 编译钩子（输出 bin\Release\net8.0-windows\GaeaZh.dll）
dotnet build -c Release

# 2. 重新用 VMProtect 加壳（保护标记写在 StartupHook.cs 的 Obfuscation 特性里）
#    VMProtect 输入目录需要同时放 0Harmony.dll
VMProtect_Con.exe GaeaZh.dll GaeaZh.vmp.dll
Copy-Item GaeaZh.vmp.dll installer\payload\GaeaZh.dll -Force

# 3. 编译安装包（输出 installer\dist\Gaea3-zh-CN-Setup_v1.0.0.exe）
ISCC.exe installer\installer.iss
```

> `Gaea.exe` 启动器与 `GaeaZhNative.dll` 是早期预编译的成品，其源码不在本仓库中，直接随 `payload` 发布。

## 许可证

译文与补丁以 **CC BY-SA 4.0** 发布（署名 + 相同方式共享），全文见 [LICENSE](LICENSE)；
来源与权利归属见 [NOTICE.md](NOTICE.md)。

## 声明

- 本汉化补丁为无偿公益汉化，完全免费分享，禁止任何形式的售卖。
- 如果你是付费购买的，请及时联系卖家申请退款。
- B 站：<https://space.bilibili.com/177308205>
- Gaea 版权归 QuadSpinner 所有，请支持正版。
