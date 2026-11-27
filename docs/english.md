# ReplyShade

ReplyShade adds on-device draft suggestions to WeChat on Windows. Open a conversation to see a light-gray suggestion in the compose box. Press Tab to insert it into the draft or Esc to dismiss it. You send the message yourself.

It can use up to eight recent on-screen messages, including your own, to suggest a reply or follow-up. It can also complete the draft you have started typing. Windows OCR and the model run locally.

1. Download the [Windows x64 ZIP](https://github.com/jg8421/replyshade/releases/latest) and extract it.
2. Run `.Setup-Model.ps1` in the extracted folder to download and verify the model, or [download the 1.5B GGUF](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/blob/main/qwen2.5-1.5b-instruct-q4_k_m.gguf) directly and save it in `model`. The first download is about 1.12 GB.
3. Run `ReplyShade.exe` and return to WeChat. Pause or quit from the system tray.

Developed on Windows 11 x64 with WeChat 4.2.1.9. Results depend on the WeChat layout and the installed Windows OCR language. The preview executable is unsigned. ReplyShade is an independent utility and is unaffiliated with Tencent.

[中文介绍](../README.md) · [Third-party notices](../THIRD-PARTY-NOTICES.md)
