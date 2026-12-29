**第一次安装请下载 LdApprovalHelper-win-x64.zip**，解压后在该目录打开 PowerShell。使用 Codex 的同事可执行以下命令，给当前 Windows 账号开启自动申请。

```powershell
.\Install.ps1 -Client Codex -EnableAutoRequest
```

要先试用可以去掉 `-EnableAutoRequest`，只做检查或手动试填。Claude Code 用户将 `Codex` 换成 `Claude`。

助手只向本机绿盾分配的流程发起解密申请。实际审批由公司处理。首次使用请先用非敏感加密文件执行 `prepare` 核对表单。本版已用模拟审批窗验证，尚未在启用加密的绿盾环境验证真实送达。未识别的界面会停止，避免误发。

[安装详情、状态和排查](https://github.com/Alooswr/ld-approval-helper#readme) · [更新验签信息](https://github.com/Alooswr/ld-approval-helper/blob/main/src/ReleaseKey.cs)
