# Changelog

格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。

## [Unreleased]

## [0.1.0] - 2026-12-03

首个公开版本。

### Added

- 划词取词：UIA `TextPattern` 优先，专用 STA 线程 + 超时看门狗；剪贴板回退带四道安全闸
- 7 个内置动作：翻译、解释、总结、提问、搜索、复制、润色
- system + user 分层提示词，中英双语，按动作设温度，支持自定义与恢复默认
- 流式结果窗：多轮追问、Markdown、图钉、失焦收起、分层 Esc、复制/重试/停止
- 历史记录（JSONL）：搜索、复制、重新执行、删除、清空
- 截图翻译 / 截图问答：多显示器冻结帧覆盖层、框选、纯模型视觉识别
- 视觉模型默认跟随主接口（`deepseek-flash`），无需单独配置
- 应用黑名单 / 白名单
- 多显示器与混合 DPI 定位
- 单实例、全局异常日志、API 错误中文化与自动重试
