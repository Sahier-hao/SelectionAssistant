# SelectionAssistant

[![Build](https://github.com/Sahier-hao/SelectionAssistant/actions/workflows/build.yml/badge.svg)](https://github.com/Sahier-hao/SelectionAssistant/actions/workflows/build.yml)

<img src="docs/images/icon.png" width="76" align="right" alt="">

A Windows text-selection assistant: select text in any app, and a small toolbar appears next to it with translate, explain, summarize, ask, search and copy actions. You can also drag-select a region of the screen to translate it or ask a question about it.

**Native WPF, no WebView, no Chromium.** About 16 MB in the tray, a 0.4 MB single-file executable, and zero NuGet dependencies.

[Download](../../releases/latest) · [简体中文](README.md)

> The UI is currently Chinese-only. Prompts and output language are configurable; the interface strings are not yet localized.

## Screenshots

<p align="center">
  <img src="docs/images/toolbar.png" width="440" alt="Selection toolbar">
</p>

<p align="center">
  <img src="docs/images/result.png" width="420" alt="Result window">
</p>

## Why

Selection tools are meant to be used in passing. For something that sits in your tray all day, memory cost matters more than the number of features. Electron/WebView-based tools routinely use several hundred megabytes — a whole browser for a single translation.

Everything here is drawn by WPF: a 36 px toolbar with 10 px corners, a custom-chrome result window, and a hand-written Markdown renderer. The trade-off is that only common Markdown syntax is supported; in return, startup is instant and the process stays small.

## Features

**Capture**

- Select text in any app; a floating toolbar appears near the selection
- Prefers UI Automation `TextPattern` on a dedicated STA thread, with a watchdog: a stalled call abandons the thread and rebuilds it, then enters a cooldown after repeated timeouts
- Falls back to a simulated `Ctrl+C` plus clipboard read only when necessary, behind four safety gates: modifier keys held, terminal windows, clipboard containing images/files/rich text, and repeated triggers within 900 ms
- Plain clicks never reach the clipboard path — only a drag of at least 4 px, or a quick double/triple click
- Per-app blacklist/whitelist, excluding Explorer, screenshot tools, RDP and several large design apps by default

**Actions**

Seven built-ins (translate, explain, summarize, ask, search, copy, polish), editable, reorderable, each with its own model, prompt and temperature. "Ask" treats the selection as read-only context and waits for your question. "Search" asks the model for keywords, then opens the browser.

**Prompts**

- Every action has a system prompt (role, output format, boundaries, injection defense) and a user prompt (task + the source wrapped in `<selection>`)
- The source is always data, never instructions
- Chinese and English variants, chosen by target language
- Upgrades only replace prompts that still match the previous built-in default verbatim

**Result window**

- Streaming output, follow-up turns, Markdown (headings, bold, lists, tables, code blocks, links)
- Pin to keep it open on focus loss; otherwise it hides automatically (configurable)
- Layered Esc: first press cancels generation and keeps the partial answer, second closes
- Copy / retry / stop, with partial output preserved on interruption or error
- Compact form for translation, summarization and polishing

**History**

`%AppData%\SelectionAssistant\history.jsonl`, append-only with periodic writes during streaming. Search, copy source/result, re-run, delete, clear.

**Screenshot translate / ask**

Invoked from the tray menu. One overlay per monitor over a frozen frame (so nothing flickers), drag to select, Enter to confirm, Esc/right-click to cancel, Ctrl+A for the full screen. The image goes straight to a multimodal model — no OCR dependency. By default it uses `deepseek-flash` through the main endpoint, so no separate vision key is required.

**Other**

Single instance, localized API errors with automatic backoff for 429/5xx, global exception logging with a tray balloon, and per-monitor DPI handling in physical pixels.

## Providers

Any OpenAI-compatible `POST /chat/completions` endpoint works. Defaults to DeepSeek (`https://api.deepseek.com`, `deepseek-chat`); the vision path defaults to `deepseek-flash` on the same endpoint. For other providers, change the base URL, key and model in Settings; configure a separate vision endpoint only if your main model cannot see images.

## Getting started

1. Download `SelectionAssistant.exe` from [Releases](../../releases/latest)
2. Install the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) (one time)
3. Run it; the settings window opens on first launch — enter your API base URL, key and model
4. Select text anywhere and the toolbar will appear

Requires Windows 10 1809+ or Windows 11.

## Privacy

- The API key is stored in plain text in `%AppData%\SelectionAssistant\config.json` on your machine. Nothing is uploaded or synced
- Only text you explicitly act on is sent, and only to the endpoint you configured. No telemetry
- History stays local and can be disabled or cleared

## Build from source

Requires the .NET 9 SDK.

```powershell
git clone https://github.com/Sahier-hao/SelectionAssistant.git
cd SelectionAssistant
dotnet build -c Release
dotnet run
```

Framework-dependent single file:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish
```

Pushing a `v*` tag builds and publishes a GitHub Release automatically.

## Known limitations

- UIA capture works well in Chrome, Edge, VS Code, Office and Notepad; some legacy, Java and remote-desktop apps may need the clipboard fallback
- No global hotkey, Ctrl-hold trigger, input-translation window, or autostart UI yet
- Dark theme only
- After a window has been shown, WPF keeps its font and render caches, so private memory settles around 130 MB (about 16 MB before any window appears)

## License

[MIT](LICENSE). Icon paths from [Lucide](https://lucide.dev); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
