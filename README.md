# SingBoxGUI

适用于 Windows x64 的 sing-box 桌面客户端。使用 WinUI 3、.NET 11 和 Velopack，支持订阅导入、本地配置切换、规则集编辑、内核管理、网络面板、日志和托盘操作。

## 下载与启动

从 [GitHub Releases](../../releases) 选择便携包或安装包。尚未发布正式版时，可在 [Actions](../../actions/workflows/build.yml) 的成功构建中下载 `SingBoxGUI-win-x64-packages`。

| 文件 | 用途 |
| --- | --- |
| `SingBoxGUI-版本-win-x64.zip` | Native AOT 便携版，免装 .NET。首次启动可下载内核或选择已有内核。 |
| `SingBoxGUI-版本-win-x64-with-assets.zip` | Native AOT 便携版，另含已校验的 Windows x64 版 sing-box 和 libcronet。 |
| `SingBoxGUI-版本-win-x64-framework-dependent-Setup.exe` | 安装版，使用系统的 .NET 11 x64。不捆绑 .NET 和内核，包含 WinUI 所需的 Windows App SDK。 |
| `*-full.*.nupkg.zip` 和 `*-delta.*.nupkg.zip` | 仅供应用内更新使用，无需手动下载。 |

**安装版**　运行 `Setup.exe`。安装程序会检查系统的 .NET Runtime 11.0 x64（`Microsoft.NETCore.App`）。已安装兼容版本时直接使用，缺少时点击确认即可从微软下载并安装，Windows 可能要求管理员确认。无需安装 SDK。安装完成后自动启动，以后可从开始菜单打开。配置、订阅和内核放在 `%LOCALAPPDATA%\SingBoxGUI\Data`，与便携版分开。首次使用可在客户端内下载内核或选择已有内核。

**便携版**　将便携包完整解压到一个新的可写目录，运行根目录的 `main.exe`。请保留 `.portable`、`Update.exe` 和 `current/`。

两种版本的配置步骤相同。

1. 首次安装没有预设节点。打开「配置文件」，输入订阅名称与 HTTPS 地址，或粘贴 `sing-box://import-remote-profile?url=…` 导入链接。地址需直接返回包含出站配置的完整 sing-box JSON。
2. 如已有 JSON，点击「打开配置文件夹」，将其复制到 `custom_configs/` 后刷新列表。也可使用数据目录下已有的 `config.json` 和 `config_mixed.json`。
3. 在主页选择配置并连接。「配置文件」页可手动刷新所选订阅或解除绑定。解除订阅保留本地配置，停止自动更新。

从 4.0.1 开始，同一 Windows 会话只运行一个 SingBoxGUI。再次启动（包括从另一个便携目录启动）会尝试唤回已有窗口，不会另开内核或启动第二轮订阅刷新。切换便携目录时请先退出旧窗口。旧版自身没有单实例保护，请避免在新版运行期间另开旧版。

**隐私提示**　订阅地址由当前 Windows 账户加密保存到 `.subscriptions/`。下载的 JSON 可能含明文密码。请只导入可信来源的配置，勿分享使用过的便携目录。跨电脑迁移时需要重新绑定订阅。

## 订阅更新和账户流量

- 默认在启动时刷新所有已绑定的订阅，运行期间每 30 分钟刷新一次。在「系统设置 → 订阅自动更新」可分别关闭启动刷新或定时刷新，也可修改间隔（整数分钟）。设置立即生效，与 GUI 版本检查相互独立。
- 客户端将新配置下载到临时文件，检查 JSON 结构，并在已安装内核时通过 `sing-box check` 校验。内容改变且校验通过后才替换本地文件。更新不会重启内核、切换代理或重载当前连接，下次连接使用新配置。下载或校验失败时保留原文件。
- **刷新会覆盖订阅文件中的本地编辑。** 如需长期自定义，请另存为独立 JSON 或先解除订阅。未绑定的本地文件不会自动刷新。
- 在「主页」或「配置文件」选中订阅即可查看账户剩余流量、已用量、总额度和数据更新时间。「刷新流量」只读取原订阅链接的响应头，不覆盖配置。刷新失败时会标出失败并保留本次运行中上一次的查询结果。
- 服务端应在订阅成功响应中提供 `Subscription-Userinfo`，例如 `upload=8500000000; download=55000000000; total=250000000000`，数值单位为字节。以上示例剩余 186.5 GB（十进制）。缺失或无效的额度信息不会阻止更新配置，也不会用本机流量估算账户余额。

## 应用更新

「关于」可手动检查 GUI 更新。「设置」可控制自动检查和预发布版本。客户端匿名读取公开的 GitHub Releases，按版本标签和应用 ID 匹配完整包及增量包。便携版使用 `SingBoxGUI`，安装版使用 `SingBoxGUI.Fdd`，升级时保持原有版本类型。下载时验证长度与 SHA-256，重启前校验重建包的文件内容。更新保留用户配置和内核。

本地编译的默认更新仓库是 `lbdslbds/SingBoxGUI`。执行 `dotnet publish` 时可传入 `-p:GuiRepository=owner/repo`。Actions 默认使用当前仓库，可通过仓库变量 `GUI_REPOSITORY` 指定其他公开仓库。只使用自己信任的更新源。内核更新独立使用 [SagerNet/sing-box](https://github.com/SagerNet/sing-box)。

## 从源码构建

准备 Windows x64、.NET 11 SDK、Visual Studio 的 C++ 桌面开发工具与 Windows SDK、PowerShell 7、Python 3.11 或更高版本。在仓库根目录运行以下命令。Python 脚本仅使用标准库。

```powershell
dotnet tool restore
./scripts/build_helper.cmd
python scripts/update_sing_box.py
dotnet publish sing-box/main.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifiers=win-x64 -r win-x64 --self-contained true -o output/main
python scripts/package_gui.py
dotnet publish sing-box/main.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifiers=win-x64 -r win-x64 --self-contained false -p:PublishAot=false -p:IntermediateOutputPath=obj/framework-dependent/ -o output/framework-dependent
python scripts/package_gui.py --framework-dependent
```

产物位于 `artifacts/v4/`。控制台辅助程序由仓库中的 C 源码编译。构建脚本根据 `scripts/kernel.lock.json` 下载上游内核，并校验整个压缩包。向 `scripts/package_gui.py` 传入 `--previous` 和同一应用 ID 的上个稳定版完整更新包的路径可生成增量包。

## 测试与发布

```powershell
python -m unittest discover -s tests -v
dotnet run --project tests/GuiTests/GuiTests.csproj -- (Get-Command pwsh).Source
./tests/Test-KernelInstall.ps1
./tests/test_json_builders.ps1
./tests/test_rule_validation.ps1
./tests/Test-PortablePackages.ps1
```

- [构建工作流](.github/workflows/build.yml) 启动两种便携包，在临时 Windows 运行器上安装并启动安装版，检查实际加载的系统 .NET 运行时，再通过模拟的 GitHub 响应分别执行全量和增量升级。普通推送只生成构建产物。发布时推送与 `sing-box/main.csproj` 版本一致的 `v版本号` 标签，或在手动运行时勾选 `create_release`。每次发布使用新版本号。
- [内核更新工作流](.github/workflows/update-sing-box.yml) 每天检查上游稳定版。通过校验后只提交版本和摘要。下一次构建会使用新版本。

相关项目包括 [sing-box](https://sing-box.sagernet.org/)、[Windows App SDK](https://github.com/microsoft/WindowsAppSDK) 和 [Velopack](https://github.com/velopack/velopack)。
