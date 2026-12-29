# 绿盾解密审批助手

在 Windows 嵌入式研发中，AI 遇到疑似被天锐绿盾加密的单个文件时，调用本机助手。助手先查绿盾锁标，确认后打开“申请解密”，核对文件与默认流程，填写 **嵌入式研发编译、联调和测试，由 AI 发起**，再按授权提交。审批人由各自的绿盾客户端决定。

**当前验证范围**　真实客户端已验证组件检测和无锁文件处理。自动填单、发送和回执使用模拟窗口测试。首次用于已开启加密的环境，请先用非敏感文件试填，核对实际审批流程。客户端版本或权限不符时，助手会停下并返回状态。

## 给同事安装

1. 从 [GitHub 最新版](https://github.com/Alooswr/ld-approval-helper/releases/latest) 下载 **[LdApprovalHelper-win-x64.zip](https://github.com/Alooswr/ld-approval-helper/releases/latest/download/LdApprovalHelper-win-x64.zip)**，完整解压。下载和更新均无需登录 GitHub。
2. 使用 64 位 Windows 10 或 11、.NET Framework 4.8，以及本机已登录并启用审批的绿盾。在解压目录打开 PowerShell，按需执行一条命令。无需管理员权限，执行受单位限制时由 IT 核准。
3. 打开新的 AI 会话。可先说“仅检查这个文件有没有绿盾锁标”，再用演练文件验证试填。这个助手由 AI 按任务调用，无常驻进程，也不会扫描整台电脑。

| 场景 | 安装命令 |
| --- | --- |
| Codex 开启自动申请 | `.\Install.ps1 -Client Codex -EnableAutoRequest` |
| Claude Code 开启自动申请 | `.\Install.ps1 -Client Claude -EnableAutoRequest` |
| 两者都启用 | `.\Install.ps1 -Client Both -EnableAutoRequest` |
| Codex 先验证、暂不开启自动发送 | `.\Install.ps1 -Client Codex` |
| 只装命令行 | `.\Install.ps1 -Client Cli` |

重新安装时不加 `-EnableAutoRequest` 可关闭当前 Windows 账号的自动申请。各个 AI 共用这一个开关。打开它即表示同意 AI 在上述研发任务中对确有需要的单个文件走公司审批，可能由绿盾按策略向审批服务器传送申请涉及的文件。需要人工补充密级、接收单位、期限等字段时，在客户端据实补充。

## 命令行

在 PowerShell 里执行。把示例路径换为实际需要检查的单个本地文件，支持中文和空格。也可以直接在解压目录使用 `.\LdRequest.exe`。

```powershell
$cli = "$env:LOCALAPPDATA\LdApprovalHelper\bin\LdRequest.exe"
$file = 'D:\Demo\test.c'
& $cli doctor --offline
& $cli check $file
& $cli prepare $file
```

`prepare` 仅核对、试填，**绝不点击发送**。演练结束后关闭试填窗口，避免与后续申请混在一起。下列命令会按授权尝试真实提交，需要申请时才调用。

```powershell
& $cli auto $file
```

- `check` 只查锁标，`auto` 遵守安装时选择的开关，`request` 是本次明确授权的立即申请。助手不替领导审批，不执行直接解密或外发，也不下载审批后的文件。
- PowerShell 入口为 `& "$env:LOCALAPPDATA\LdApprovalHelper\bin\ld-approval.ps1" -Action Auto -Path $file`。断网时可加 `-Offline`，只跳过 GitHub 联网检查。绿盾仍需满足公司的联网审批条件。
- 其他 AI 可按同样规则调用 [技能说明](skill/ld-approval/SKILL.md) 中的命令。即使打开自动申请，也需要 AI 实际选择这个工具。对话里禁止发送或只要求检查时使用 `check`。
- 一次只接受一个固定磁盘文件。目录、通配符、共享路径、快捷方式、重解析点会被拒绝。不要批量遍历或拆单。

## 如何看结果

标准输出为单行 JSON。以 `status` 判断结果。退出码 0 表示当前操作已正常结束，2 表示需要处理，3 表示可能已发出、缺少回执。

| 状态 | 含义和下一步 |
| --- | --- |
| `ready` | 本机发现绿盾组件和审批进程。审批链能否送达要看实际回执。 |
| `no_lock` / `detector_unavailable` | 没有查到绿盾锁标或检测组件不可用，未提交。不要据此判断文件一定是明文。 |
| `encrypted` | 检查命中绿盾锁标，尚未提交。 |
| `auto_disabled` / `prepared` | 自动发送未授权，或仅完成试填。 |
| `submitted` | 检测到客户端提交成功提示，等待审批。 |
| `receipt_unknown` / `duplicate` | 可能已发出，先到绿盾“我的申请”核对。禁止自动重试。 |
| `menu_unavailable` / `form_unavailable` / `client_unavailable` | 核对当前用户登录、加密策略和“申请解密”菜单是否可用。 |
| `existing_dialog` / `busy` | 存在其他申请窗口或调用正在进行，先处理原申请。 |
| `file_list_unverified` / `workflow_unverified` | 没能核实唯一文件的完整路径或已选定的唯一审批流程，留给本人处理。 |
| `reason_*` / `button_*` / `dialog_changed` / `file_changed` | 原因框、按钮或文件状态有变化，未自动发送。不要改用盲点坐标。 |

助手通过已注册的绿盾资源管理器图标扩展查询状态，按名称定位申请菜单和客户端表单。界面适配参考[公开操作培训资料](https://img203.kttx.cn/images/files/03601b33359b458f924c6a4e043db5b0.pdf)。不读取文件正文，不判断加密格式，不改变加密策略。审批通过不等于允许把内容交给外部 AI 服务。

防重复记录保存在 `%LOCALAPPDATA%\LdApprovalHelper\requests`，只存路径摘要、大小和修改时间。点击发送前即占位。相同路径 24 小时内或相同文件版本不会自动再次申请。换路径、其他电脑和人工提交的记录无法跨端去重。

## 更新和发布

每次调用先查本地已验签版本，最多每 15 分钟通过 [GitHub Releases](https://github.com/Alooswr/ld-approval-helper/releases) 检查一次新版。立即检查可执行 `& $cli update`。更新只下载固定仓库的 `channel.txt` 和新版 `LdRequest.exe`，无需令牌。文件路径、文件内容和审批记录不发送给 GitHub。

更新清单用 ECDSA P-256 签名，绑定项目、版本和程序 SHA-256。通过验签、散列和版本检查后才切换，更新中断继续使用可验证的本机版本。初装应从可信发布页获取 ZIP，并可对照 `SHA256SUMS.txt` 核对下载。内置更新覆盖程序逻辑。安装器和 AI 技能说明如有变更，需重新安装新包。

维护者用原发布账号的 Windows 用户密钥签名。私钥不进仓库。首次建立独立发布渠道时才需要 `tools/New-PublisherKey.ps1`。本项目已固定公钥，不要重新生成。若原签名电脑不可再用，需要重新分发受信任的首装包。

- 本地构建和模拟测试运行 `.\tools\Build.ps1 -Test`。测试窗口使用合成文件和本进程的假审批窗，完全离线。
- 修改 `src/Version.cs` 的两个版本号，执行 `.\tools\Publish.ps1` 生成本地签名包并运行更新测试。
- 提交并推到 main 后，在原签名电脑运行 `.\tools\Publish.ps1 -Publish`。需要已授权的 GitHub CLI。发布工具只打包清单内文件。
