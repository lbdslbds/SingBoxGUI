# SingBoxGUI

适用于 Windows x64 的 sing-box 桌面客户端。使用 WinUI 3、.NET 11 Native AOT 和 Velopack 打包，支持订阅导入、本地配置切换、规则集编辑、内核管理、网络面板、日志和托盘操作。

## 下载与启动

从 [GitHub Releases](../../releases) 下载对应版本的便携包。尚未发布正式版时，可在 [Actions](../../actions/workflows/build.yml) 的成功构建中下载 `SingBoxGUI-win-x64-packages`。

| 文件 | 用途 |
| --- | --- |
| `SingBoxGUI-版本-win-x64.zip` | 标准版。首次启动可下载内核或选择已有内核。 |
| `SingBoxGUI-版本-win-x64-with-assets.zip` | 内含已校验的 Windows x64 版 sing-box 和 libcronet。 |
| `*-full.*.nupkg.zip` 和 `*-delta.*.nupkg.zip` | 供应用内更新使用。首次安装请选择上面的便携包。 |

1. 将便携包完整解压到一个新的可写目录，运行根目录的 `main.exe`。请保留 `.portable`、`Update.exe` 和 `current/`。
2. 首次安装没有预设节点。打开「配置文件」，输入订阅名称与 HTTPS 地址，或粘贴 `sing-box://import-remote-profile?url=…` 导入链接。地址需直接返回包含出站配置的完整 sing-box JSON。
3. 如已有 JSON，点击「打开配置文件夹」，将其复制到 `custom_configs/` 后刷新列表。也可使用便携目录下已有的 `config.json` 和 `config_mixed.json`。
4. 在主页选择配置并连接。刷新订阅会覆盖对应的本地文件，解除订阅会保留该文件。

**隐私提示**　订阅地址由当前 Windows 账户加密保存到 `.subscriptions/`。下载的 JSON 可能含明文密码。请只导入可信来源的配置，勿分享使用过的便携目录。跨电脑迁移时需要重新绑定订阅。

## 应用更新

「关于」可手动检查 GUI 更新。「设置」可控制自动检查和预发布版本。客户端匿名读取公开的 GitHub Releases，按版本标签匹配完整包及增量包。下载时验证长度与 SHA-256，重启前校验重建包的文件内容。更新保留便携目录中的用户配置和内核。

本地编译的默认更新仓库是 `lbdslbds/SingBoxGUI`。执行 `dotnet publish` 时可传入 `-p:GuiRepository=owner/repo`。Actions 默认使用当前仓库，可通过仓库变量 `GUI_REPOSITORY` 指定其他公开仓库。只使用自己信任的更新源。内核更新独立使用 [SagerNet/sing-box](https://github.com/SagerNet/sing-box)。

## 从源码构建

准备 Windows x64、.NET 11 SDK、Visual Studio 的 C++ 桌面开发工具与 Windows SDK、PowerShell 7、Python 3.11 或更高版本。在仓库根目录运行以下命令。Python 脚本仅使用标准库。

```powershell
dotnet tool restore
./scripts/build_helper.cmd
python scripts/update_sing_box.py
dotnet publish sing-box/main.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifiers=win-x64 -r win-x64 --self-contained true -o output/main
python scripts/package_gui.py
```

产物位于 `artifacts/v4/`。控制台辅助程序由仓库中的 C 源码编译。构建脚本根据 `scripts/kernel.lock.json` 下载上游内核，并校验整个压缩包。向 `scripts/package_gui.py` 传入 `--previous` 和上个稳定版完整更新包的路径可生成增量包。

## 测试与发布

```powershell
python -m unittest discover -s tests -v
dotnet run --project tests/GuiTests/GuiTests.csproj -- (Get-Command pwsh).Source
./tests/Test-KernelInstall.ps1
./tests/test_json_builders.ps1
./tests/test_rule_validation.ps1
./tests/Test-PortablePackages.ps1
```

- [构建工作流](.github/workflows/build.yml) 运行测试，启动两种便携包，并通过模拟的 GitHub 响应执行真实的全量和增量升级。普通推送只生成构建产物。发布时推送与 `sing-box/main.csproj` 版本一致的 `v版本号` 标签，或在手动运行时勾选 `create_release`。每次发布使用新版本号。
- [内核更新工作流](.github/workflows/update-sing-box.yml) 每天检查上游稳定版。通过校验后只提交版本和摘要。下一次构建会使用新版本。

相关项目包括 [sing-box](https://sing-box.sagernet.org/)、[Windows App SDK](https://github.com/microsoft/WindowsAppSDK) 和 [Velopack](https://github.com/velopack/velopack)。
