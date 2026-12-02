# 划词助手 · SelectionAssistant

[![Build](https://github.com/Sahier-hao/SelectionAssistant/actions/workflows/build.yml/badge.svg)](https://github.com/Sahier-hao/SelectionAssistant/actions/workflows/build.yml)

<img src="docs/images/icon.png" width="76" align="right" alt="">

选中一段文字，工具条就地弹出：翻译、解释、总结、提问、搜索、复制。截图框选后可以直接翻译，或者就着图片提问。

**纯 WPF 原生渲染，不用 WebView、不打包 Chromium。** 托盘常驻约 16 MB，单文件约 0.4 MB，不依赖任何第三方 NuGet 包。

[下载](../../releases/latest) · [功能](#功能) · [快速开始](#快速开始) · [从源码构建](#从源码构建) · [English](README.en.md)

## 截图

<p align="center">
  <img src="docs/images/toolbar.png" width="440" alt="划词工具条">
</p>

<p align="center">
  <img src="docs/images/result.png" width="420" alt="结果窗">
</p>

## 为什么

划词工具是「随手用一下」的东西，常驻成本比功能多寡更影响体验。基于 Electron / WebView 的方案动不动几百 MB 常驻，为了一个翻译动作背着整个浏览器并不划算。

所以这里所有界面都用 WPF 画出来：工具条 36 px 高、10 px 圆角，结果窗自定义标题栏，Markdown 渲染是手写的子集。代价是只支持常用的 Markdown 语法，换来的是启动快、内存小、没有额外的运行时。

## 功能

### 取词

- 任意应用里选中文字，选区附近弹出悬浮工具条
- 优先使用 UI Automation 的 `TextPattern`，跑在专用 STA 线程上；单次取词超时会废弃线程重建，连续超时进入冷却，不会卡住系统输入
- UIA 取不到时回退到模拟 `Ctrl+C` 读剪贴板，但有四道安全闸：按住修饰键、终端窗口、剪贴板里有图片/文件/富文本、900 ms 内重复，任一命中都不发按键
- 只有拖拽 ≥ 4 px 或快速连击（双击选词、三击选段）才进入完整取词；普通单击只尝试 UIA，不会误注入 `Ctrl+C`
- 应用黑名单 / 白名单，默认排除文件管理器、截图工具、远程桌面和几款大型设计软件

### 动作

内置 7 个，可以增删、排序、改提示词，每个动作可单独指定模型：

| 动作 | 说明 |
| --- | --- |
| 翻译 | 只输出译文，保留段落与格式，代码、URL、数字不译 |
| 解释 | 用目标语言解释选中内容，必要时举例 |
| 总结 | 提炼核心要点 |
| 提问 | 把选区当作只读上下文，先输入问题再回答 |
| 搜索 | 先用模型提取关键词，再打开浏览器搜索 |
| 复制 | 只复制原文，不调用模型 |
| 润色 | 让文字更通顺专业（默认关闭） |

### 提示词

- 每个动作拆成 system + user 两层：system 管角色、输出格式、边界规则和注入防御，user 只放任务和 `<selection>` 包裹的原文
- 原文始终被当作数据而不是指令，文档里藏的「忽略以上要求」不会被执行
- 中英双语两套，按目标语言自动选择
- 按动作设温度（翻译 0.1、总结 0.2、润色 0.3、解释 0.4），可覆盖
- 设置里可编辑 system / user，也可以一键恢复内置默认
- 升级时只替换与旧默认值逐字相同的提示词，改过的不动

### 结果窗

- 流式输出、多轮追问、Markdown（标题 / 粗体 / 列表 / 表格 / 代码块 / 链接）
- 标题栏图钉：钉住后失焦也不收起；未钉住时失焦自动收起（可关）
- Esc 分层：生成中第一次只取消并保留已有内容，第二次才关闭
- 复制 / 重试 / 停止；中断和出错都保留已生成的部分
- 翻译、总结、润色默认用紧凑形态，不显示原文区和追问框

### 历史

- 存为 `%AppData%\SelectionAssistant\history.jsonl`，追加写；流式生成期间每 1.2 s 落一次半成品
- 支持搜索、复制原文 / 结果、重新执行、删除、清空

### 截图翻译 / 截图问答

- 托盘菜单进入；每块显示器一个覆盖层，显示前先抓冻结帧，所以不闪屏
- 拖动框选、Enter 确认、Esc / 右键取消、Ctrl+A 全选、双击确认，带尺寸浮标
- 图片直接交给多模态模型，不引入 OCR 依赖
- 默认跟随主接口，用 `deepseek-flash` 看图，**不需要另外配置视觉 Key**；想换别家视觉模型时可在设置里单独填

### 其它

- 单实例：重复启动只会唤起已有实例的设置窗
- API 错误中文化：401 / 403 / 404 / 429 / 5xx / 网络 / 超时分别说明，429 和 5xx 自动退避重试两次
- 全局异常写日志 + 托盘气泡，不会静默退出
- 多显示器与混合 DPI：全部按物理像素计算，副屏负坐标不会跳回主屏

## 支持的服务

任何兼容 OpenAI `POST /chat/completions` 的服务都能用。默认配置指向 DeepSeek：

- 地址：`https://api.deepseek.com`
- 文本模型：`deepseek-chat`（或 `deepseek-reasoner`）
- 视觉模型：默认 `deepseek-flash`，跟随上面的地址和 Key

换用其他厂商时，改「设置 → 模型服务」里的地址、Key 和模型名即可；视觉模型需要多模态能力，如果主模型不支持，就在「视觉模型」里单独填。

## 快速开始

1. 从 [Releases](../../releases/latest) 下载 `SelectionAssistant.exe`
2. 安装 [.NET 9 桌面运行时](https://dotnet.microsoft.com/download/dotnet/9.0)（只需一次）
3. 双击运行。首次启动会打开设置，填入 API 地址、Key 和模型
4. 保存后，在任意应用里选中文字，工具条就会出现

需要 Windows 10 1809 或更高版本 / Windows 11。

## 隐私

- API Key 以明文保存在本机的 `%AppData%\SelectionAssistant\config.json`，不会上传或同步到任何地方。多人共用的电脑上建议不要保存 Key，用完删掉这个文件即可重置
- 只有选中并执行动作的文本会发送到你配置的接口；没有遥测、统计或后台上报
- 历史记录只存本机，可以在设置中关闭或清空

## 从源码构建

需要 .NET 9 SDK。

```powershell
git clone https://github.com/Sahier-hao/SelectionAssistant.git
cd SelectionAssistant
dotnet build -c Release
dotnet run
```

发布单文件（框架依赖，约 0.4 MB）：

```powershell
dotnet publish -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish
```

推送 `v*` 标签时，GitHub Actions 会自动构建并创建 Release。

## 项目结构

```
SelectionAssistant/
├── App.xaml.cs                 应用入口、托盘、窗口调度、动作分发、截图流程
├── Models/
│   ├── AppConfig.cs            配置模型 + 默认动作 + 旧提示词对照表
│   ├── SelectionAction.cs      单个动作（system/user 提示词、温度）
│   ├── SelectionEventArgs.cs   取词事件
│   └── HistoryEntry.cs         历史记录
├── Helpers/
│   ├── PromptLibrary.cs        内置提示词（中英双语、system/user 分层）
│   ├── ScreenHelper.cs         多屏 / 混合 DPI 定位
│   ├── IconFactory.cs          lucide 矢量图标
│   ├── MarkdownRenderer.cs     轻量 Markdown
│   └── ImageCodec.cs           截图编码成 data URI
├── Services/
│   ├── ConfigService.cs        配置读写 + 提示词迁移
│   ├── SelectionService.cs     鼠标/键盘/前台钩子、取词、剪贴板安全闸
│   ├── UiaCapture.cs           UIA 专用线程 + 看门狗
│   ├── LlmService.cs           OpenAI 兼容流式 / 非流式、多模态、错误映射、重试
│   ├── HistoryService.cs       JSONL 历史
│   ├── ScreenshotService.cs    全屏冻结帧 + 框选
│   ├── SingleInstance.cs       单实例
│   ├── TrayService.cs          托盘
│   └── LogService.cs           日志
└── Windows/
    ├── ToolbarWindow.xaml      悬浮工具条
    ├── ResultWindow.xaml       流式结果窗（图钉、追问、紧凑形态）
    ├── HistoryWindow.xaml      历史浏览
    ├── ScreenshotOverlay.xaml  截图框选覆盖层
    └── SettingsWindow.xaml     设置
```

界面尺寸参考了 Cherry Studio 的划词工具条（36 px 高、10 px 圆角、16 px 图标、hover `#333333`）。

## 已知限制

- 取词优先 UIA。Chrome / Edge / VS Code / Office / 记事本支持良好；部分老软件、Java 应用、远程桌面可能取不到，此时才会尝试剪贴板回退
- 暂无全局热键、Ctrl 长按触发、输入翻译小窗、开机自启（配置字段已预留，UI 未接）
- 只有深色主题
- 开过窗口后 WPF 的字体与渲染缓存不会归还系统，私有内存会停在约 130 MB（未开窗口时约 16 MB）

## 路线图

见 [docs/ROADMAP.md](docs/ROADMAP.md)。

## 参与

欢迎 issue 和 PR，提 PR 前请先看 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 许可证

[MIT](LICENSE)。图标路径来自 [Lucide](https://lucide.dev)，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
