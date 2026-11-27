# ReplyShade

ReplyShade adds on-device draft suggestions to WeChat on Windows. Open a conversation to see a light-gray suggestion in the compose box. Press Tab to insert it into the draft or Esc to dismiss it. You send the message yourself.

It can use up to eight recent on-screen messages, including your own. It looks for the latest message with text to respond to, even when a sticker or image follows, and uses readable location and link titles for context. Windows OCR and the model run locally.

To personalize the tone, open a past conversation with a received message and your reply both visible, then press Ctrl+Alt+L. You can also import a UTF-8 TSV from the tray with two tab-separated columns for incoming message and reply. The app uses matching tone preferences by situation and language while taking the facts from the current conversation. Style preferences and deduplication fingerprints are encrypted for the current Windows user. You can clear them from the tray.

1. Download the [Windows x64 ZIP](https://github.com/jg8421/replyshade/releases/latest) and extract it.
2. Run `.\Setup-Model.ps1` in the extracted folder to download and verify the model, or [download the 1.5B GGUF](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/blob/main/qwen2.5-1.5b-instruct-q4_k_m.gguf) directly and save it in `model`. The first download is about 1.12 GB. If you're upgrading, you can reuse your existing model.
3. Run `ReplyShade.exe` and return to WeChat. Pause or quit from the system tray.

Developed on Windows 11 x64 with WeChat 4.2.1.9. Results depend on the WeChat layout and the installed Windows OCR language. The preview executable is unsigned. ReplyShade is an independent utility and is unaffiliated with Tencent.

[中文介绍](../README.md) · [Third-party notices](../THIRD-PARTY-NOTICES.md)
