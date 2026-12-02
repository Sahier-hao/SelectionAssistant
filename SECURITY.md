# 安全策略

## 报告漏洞

请通过 GitHub 的 [Private vulnerability reporting](../../security/advisories/new) 私密报告，不要先开公开 issue。描述复现步骤、影响范围和系统版本，通常会在几天内回复。

## 设计说明

### API Key

- 保存在本机 `%AppData%\SelectionAssistant\config.json`，**明文**
- 不会上传、同步或写入日志
- 日志里只记录 Key 长度，不记录内容
- 如果怀疑泄露，请在服务商后台吊销并重新生成

### 数据边界

- 只有用户主动执行动作的文本、截图会发送到用户配置的接口
- 没有遥测、统计或更新检查
- 历史记录保存在本机 `%AppData%\SelectionAssistant\history.jsonl`

### 权限

程序不请求管理员权限（`app.manifest` 为 `asInvoker`）。它使用：

- 低级鼠标 / 键盘钩子（`WH_MOUSE_LL` / `WH_KEYBOARD_LL`），仅用于判断划词结束与外部点击
- `SetWinEventHook` 监听前台窗口变化，用于收起窗口
- UI Automation 读取选区文本
- 仅在必要时模拟一次 `Ctrl+C`，并受多道安全闸限制

不会记录击键内容，不会截取非用户主动框选的屏幕内容。
