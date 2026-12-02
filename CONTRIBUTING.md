# 参与开发

## 环境

- Windows 10 1809+ / Windows 11
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- 可选：Visual Studio 2022 17.12+ 或 JetBrains Rider

```powershell
dotnet build -c Release
dotnet run
```

这是托盘常驻程序，启动后不会出现主窗口。第一次运行会自动打开设置；之后在任意应用里选中文字即可测试。

## 代码约定

- C# 文件使用 4 空格缩进，UTF-8，行尾 CRLF；`.editorconfig` 已配置
- 保持「零第三方 NuGet 依赖」：能用 BCL 和 WPF 内置能力解决的，不要引入包
- 所有界面用 WPF 原生控件绘制，不引入 WebView / Chromium
- 注释用中文，代码标识符用英文
- UI 线程不做阻塞操作；取词、UIA、网络请求都已经跑在专用线程上，新增逻辑请沿用
- 全局钩子和剪贴板回退属于高风险路径，改动前先看 `Services/SelectionService.cs` 里的安全闸，不要削弱现有检查

## 提交

使用 [Conventional Commits](https://www.conventionalcommits.org/zh-hans/)：

```
feat: 支持全局热键触发
fix: 副屏负坐标下工具条跳回主屏
docs: 补充剪贴板回退的说明
```

- 一个提交只做一件事，避免把重构和功能混在一起
- 提交前跑一遍 `dotnet build -c Release`，确保无新增警告

## Pull Request

- 说明改了什么、为什么改、怎么验证
- 涉及取词、钩子、剪贴板的改动，请描述测试过的应用和环境
- 新增功能请同步更新 `README.md`；用户可见的变化补一条 `CHANGELOG.md`

## 报告问题

请附带：

- Windows 版本与显示缩放比例
- 出问题的应用名称和版本（取词相关问题）
- `%AppData%\SelectionAssistant\app.log` 中相关片段（注意先删掉 Key 等敏感信息）
