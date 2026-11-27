# ReplyShade · 灰字接话

给 Windows 微信加上本地 AI 草稿建议。打开聊天，浅灰色的建议就会出现在输入框里。按 <kbd>Tab</kbd> 填入草稿，最后由你决定怎么发。

[下载 Windows 预览版](https://github.com/jg8421/replyshade/releases/latest) · [English overview](docs/english.md)

![ReplyShade 合成示意。按 Tab 将浮层建议填入草稿。](docs/replyshade-demo.svg)

## 它怎么接话

- 参考屏幕上最近最多 8 条可识别的消息，包括你自己发的。回复会接住对方最后一轮里的可读文字，地点和链接卡片的标题用来补充语境。
- 对方新发消息时建议回复，你已经回过时也能建议补充或追问。
- 输入了几个字，可以继续补全。<kbd>Esc</kbd> 隐藏建议，<kbd>Tab</kbd> 只填入文字。
- Windows OCR 与 Qwen 模型都在本机运行，日常使用无需 API Key。

## 参考你的历史回法

在微信中打开旧对话，让对方的消息和你当时发出的回复同时可见，再按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>L</kbd>。也可以从系统托盘导入 UTF-8 TSV 文件。每行两列，依次为收到的消息和你的回复，用 Tab 分隔。

助手按场景、语言和可辨的正式程度挑选语气特征。当前聊天决定时间、地点和其他事实。语气特征和去重指纹由当前 Windows 用户加密保存，可以从托盘清除。

## 三步启动

1. 从 [Releases](https://github.com/jg8421/replyshade/releases/latest) 下载 Windows x64 ZIP 并解压。
2. 在解压目录打开 PowerShell，运行 `.\Setup-Model.ps1`。默认下载约 1.12 GB 的 1.5B 模型，下载完会校验 SHA-256。也可以[手动下载模型](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/blob/main/qwen2.5-1.5b-instruct-q4_k_m.gguf)，放进解压目录的 `model` 文件夹。
3. 打开 `ReplyShade.exe`，切回微信。程序在系统托盘提供暂停和退出。

需要较小的模型时，可运行 `.\Setup-Model.ps1 -Compact` 安装约 491 MB 的 0.5B 模型。两个模型同时存在时，优先使用 1.5B。升级时可以继续使用原来下载的模型。

## 兼容范围

Windows 11 x64。当前版本在电脑版微信 4.2.1.9 上开发。输入框定位和聊天文字识别取决于窗口布局、主题和本机 OCR 语言。支持的 Vulkan 显卡可使用随包的 GPU 后端，CPU 后端也已随包提供。预览版程序未做代码签名。

## 从源码构建

在 PowerShell 中运行 `.\Build.ps1`，生成 `ReplyShade.exe`。运行所需的 llama.cpp 组件可从 Release ZIP 的 `model` 目录取得，再用上面的步骤下载模型。构建使用 Windows 自带的 .NET Framework 编译器和 WinRT 元数据。

独立工具，和腾讯微信没有隶属关系。第三方许可见[依赖和许可](THIRD-PARTY-NOTICES.md)。
