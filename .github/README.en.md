<p align="center"><a href="README.md">Français</a> · <b>English</b></p>

<h1 align="center"><img src="../assets/perlia-logo.png" alt="" width="72"><br>Perlia</h1>

<p align="center"><b>A private AI that runs on your own PC, on an AMD graphics card.</b><br>
A Windows app to chat, read your documents, look at your photos and work in your folders.<br>
No account, no subscription, no CUDA.</p>

<p align="center">
  <a href="https://github.com/ulrikadam/perlia/releases/latest"><img src="https://img.shields.io/github/v/release/ulrikadam/perlia?label=version&color=0f6e5c" alt="Latest version"></a>
  <img src="https://img.shields.io/badge/Windows-11-0f6e5c" alt="Windows 11">
  <img src="https://img.shields.io/badge/AMD%20Radeon-Vulkan%201.3-0f6e5c" alt="AMD Radeon, Vulkan 1.3">
  <a href="../LICENSE"><img src="https://img.shields.io/badge/license-Apache%202.0-0f6e5c" alt="Apache 2.0 license"></a>
</p>

<p align="center">
  <a href="https://github.com/ulrikadam/perlia/releases/latest"><b>⬇ Download for Windows</b></a> ·
  <a href="#install">Install</a> ·
  <a href="#what-you-need">What you need</a> ·
  <a href="#your-data">Your data</a> ·
  <a href="#questions">Questions</a>
</p>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-photo-en-dark.png">
  <img src="../assets/perlia-photo-en-light.png" alt="Perlia reads the photo of a receipt, puts the three most expensive items in a table and checks the total" width="100%">
</picture>

Perlia runs **Qwen4-35B-A3B**, a large language model, directly on your PC. Your questions, documents and images stay there. Every image on this page shows real answers from the model, on made-up documents.

## At real speed

<img src="../assets/perlia-film-en.gif" alt="A question asked to Perlia, then the answer being written in a few seconds, with a table" width="100%">

Recorded on a Radeon RX 7800 XT 16 GB, not sped up.

## A small website, from the first word to the correction

<img src="../assets/perlia-site-en.gif" alt="Perlia is asked for a guestbook in PHP. It writes the page, waits for approval, starts a small server and opens the site. Someone signs the book, then Perlia changes the color and where the date goes." width="100%">

Perlia writes the site, runs it on the PC, then corrects it. The moments when the model writes are sped up, and the image says by how much. PHP was already installed on this PC.

## What you can do

### Give it a folder

The model tidies, renames, corrects and creates files, including Word and Excel. **It shows every change and waits for your approval.** Any change it makes this way can be undone.

**It asks before it creates.** “Make me a small game” leaves many choices open: Perlia asks you where you will play it and what you want, and you click on your answers. A web page then opens by itself in a window, without Internet, and is saved with one click. There is nothing to install.

**It runs and tries what it writes.** PHP, Node, npm, git, Python: the model runs these programs in your folder, reads the errors and fixes them. A site in PHP opens in its own window. **Perlia shows you each command and waits for your approval**, or you allow them for the whole chat. What can delete files or change Windows is pointed out and asked again. **Perlia copies the folder before each program**: you see what it changed there, and you can undo it. These programs have the same rights as you on the PC, and what they do outside the folder or on the Internet cannot be undone: read before you accept.

**The web pages it writes are tried out.** After your approval, Perlia opens the page in a hidden browser, without Internet, clicks the buttons and presses the keys. The model gets the errors found and can suggest a fix. You can turn this off in Settings.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-folder-en-dark.png">
  <img src="../assets/perlia-folder-en-light.png" alt="Perlia asks for approval before changing a budget file, with removed lines in red and added lines in green" width="100%">
</picture>

### Have it analyze a table

Attach an Excel workbook or a CSV file and ask your question. Instead of calculating in its head, the model writes a small Python program, runs it, and answers with a chart if you want one. In an open folder, it can also rename photos after their date, combine several workbooks or make a PDF.

A simple calculation runs without a question. **For the rest, Perlia shows you the program and waits for your approval.** If you prefer, a setting keeps the calculations in a closed box of Windows, without Internet and on copies of your files. Python is downloaded once (53 MB) if you turn it on in Settings.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-calculation-en-dark.png">
  <img src="../assets/perlia-calculation-en-light.png" alt="A chart of sales by month drawn by Perlia from a CSV file, with two sentences on how they changed" width="100%">
</picture>

### Have it use a browser

Turn it on in Settings, “Browser”, then ask for example “Find the cheapest two-person tent on this site” or “Fill in this form”. The model opens a separate Chrome or Edge window, without your accounts, and you see what it does.

**You stay in control.** It waits for your approval for each new site, and before a click that may send, publish or order. It does not pay, and fills in neither passwords nor bank cards: that is for you to do. You can also connect your own Chrome, with your accounts open, but only by hand and for the session.

### Have it program an electronic board

Plug in an Arduino, an ESP32 or a Raspberry Pi Pico by USB, turn this on in Settings, “Boards”, then ask for example “Make the LED of my board blink” or “Read the temperature from my sensor”. The model recognizes the board, writes the program, corrects its errors, sends it and reads what the board answers.

**Nothing is sent without your approval.** You see the program before each upload.

**It draws the wiring.** With a sensor or a motor, the model first draws the wires to connect, with their colors. Then send it a photo: it compares it with the drawing, wire by wire. It can be wrong: check for yourself too, above all the power supply.

**You watch the board live.** “Watch live” shows what it writes, with a curve for each value. Say “warn me if it goes above 30 degrees” or “record the temperature in Excel all night”: Perlia carries on near the clock, even with its window closed, as long as the PC stays on.

**The model does not see your Wi-Fi password.** You type it in a field of Perlia, which keeps it encrypted on your PC and puts it in the program as it is sent. The board itself does hold it.

**In Python too.** Perlia can install MicroPython on an ESP32 (S2, S3, C3 and C6 included) or a Raspberry Pi Pico.

**The old program is not lost.** Before replacing it, Perlia copies it to your PC, and “Put the old program back” puts it back on the board. This works with most Arduino and ESP32 boards, not with boards such as the Arduino Leonardo or the Raspberry Pi Pico. The copy of an Arduino holds only its program. That of an ESP32 also holds its settings, so sometimes a Wi-Fi password: it stays with the discussion, and the model does not see it.

Perlia uses your Arduino IDE if you have it. Otherwise it downloads the Arduino tools when you ask for them: 20 MB, then those of your board, from 65 MB for an Arduino Uno to 2 GB for an ESP32.

### Have it control an Android device

Phone, tablet or television: turn this on in Settings, “Android”, follow the three steps to connect the device, by USB or Wi-Fi, then ask for example “Set an alarm for 7 a.m. on my phone”, “Reply to Paul that I am on my way” or “Start YouTube on the TV”. The model reads the screen, touches and writes, and you watch it on the device.

**You stay in control.** It waits for your approval for each new application, and before anything that may send, publish, call, install or erase: you then see the screen and the button that it is about to touch. It does not pay, does not fill in passwords or codes, and does not open banking applications.

**Its limits.** It does not write emoji. In a game or a video, it looks at the picture and asks you before each move. So far, this has only been tried with a simulated device: tell us what goes wrong with yours.

Perlia uses Google’s free tool, adb, which it downloads when you ask for it (8 MB). USB debugging lets an accepted PC do anything on the device: turn it off when you are done.

### Search the web, with sources

Only if you turn it on. The words searched for appear above the answer, and each source opens with a click.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-web-en-dark.png">
  <img src="../assets/perlia-web-en-light.png" alt="An answer from Perlia about the next total solar eclipse, with numbered sources" width="100%">
</picture>

### Ask it for a drawing

A logo, an icon, a diagram or a simple illustration: the model draws it, and Perlia shows it in the answer. You can save it as an image or as SVG, a format that stays sharp at any size. There is nothing more to download.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-drawing-en-dark.png">
  <img src="../assets/perlia-drawing-en-light.png" alt="A bakery logo drawn by the model in the answer, with the buttons to save it" width="100%">
</picture>

### Ask it for a picture

A photo, an illustration, a poster: Perlia creates it on your graphics card, in 25 to 30 seconds on an RX 7800 XT. You watch it take shape, then you save it. Say “the same one, but in the snow”, and it makes it again. A second model does this, Z-Image-Turbo: it takes 6.2 GB, and is only downloaded if you turn on the creation of pictures in Settings. A short text comes out well in the picture, a long one almost never. The file says that it comes from an AI.

<img src="../assets/perlia-images.jpg" alt="Five pictures created by Perlia: a lighthouse at sunset, the same one in the snow, a poster for a grape harvest festival, a fox in watercolor and a rowing boat on a mountain lake" width="100%">

Five pictures that Perlia created during the tests, asked for in French: a lighthouse at sunset, “the same one, but with snow and a storm”, a village poster, a fox in watercolor and a rowing boat early in the morning.

### Have it edit a picture

Attach a photo and say what to change: “remove the background”, “add snow”, “make the door blue”, “put the cat of the second photo in front of the bakery”. The result comes in 20 to 30 seconds on an RX 7800 XT, and you can go on from there. Without a background, the picture is saved as a transparent PNG. Your file is never changed, and “Show the original” lets you compare.

A third model does this, FLUX.2 klein 4B: it takes 2.4 GB if you already create pictures, 4.8 GB otherwise, and is only downloaded if you ask for it in Settings. The result has two million pixels at most. The model sometimes changes a small detail, and is bad at correcting a mistake in a text. Perlia is told not to undress, ridicule or stage a real person, and editing is turned off with the model without guardrails.

<img src="../assets/perlia-retouches.jpg" alt="Six pictures: a cabin by a lake, the same one in the snow, a cat on a roof, the cat without a background, the same with a Christmas hat, and the cat in front of a bakery" width="100%">

Edits that Perlia made during the tests, asked for in French, from pictures that it had created: “add snow and a warm light at the window”, “remove the background, I just want the cat”, “give it a small Christmas hat” and “put the cat on the pavement, in front of the bakery”.

### And also

| Feature | In short |
|---|---|
| 📄 **Ask about documents** | Text, Word, Excel, CSV and PDF files, even scanned ones. Use the button, drop them in the window or press Ctrl+V. For a scanned PDF, the model sees the pages themselves, up to eight per document. |
| 🖼️ **Show it an image** | Photo, drawing, chart, receipt or screenshot: the model sees it, describes it and copies out the text in it. |
| 💾 **Keep an answer** | One button saves it as a Word document. If it contains a table, another turns it into an Excel workbook. |
| 🎙️ **Talk and listen** | Dictate your question, listen to the answer. Your voice is neither sent nor recorded. Dictation needs a 0.4 GB model, downloaded on first use. The answer is read by a natural voice, created on your PC: 0.7 GB to download once, in English, French, Dutch, German or Spanish. Without it, Perlia uses the voices of Windows. |
| 🧩 **Add skills and tools** | A skill is a set of instructions the model follows, written by you or installed. An MCP connection gives it the tools of a program or a service. It asks for your approval before using them. |
| 📬 **Look into your Google services** | Gmail, Google Calendar, Drive, Tasks and Contacts: one button guides you step by step, and the model can only read. You sign in with your browser, and Perlia never sees your password. Google first asks you to create a free ID, once for all five. |
| ⚡ **Wait less** | While you type your question, Perlia starts the engine and already reads the chat and the attached documents, so the answer starts sooner. |
| 🛡️ **Choose when it asks** | In automatic mode, the model searches and reads without waiting. It always asks for your approval before changing a file, and once per chat before a search if the chat contains your data. |
| 🧠 **Teach it your habits** | Say “Remember that my name is Anna” or “Always answer in three sentences”: Perlia takes it into account in all your chats. It does not remember anything on its own. The list is in Settings, where you can correct it and erase it. |
| 📝 **See and complete its instructions** | Settings, “Instructions”, shows everything that Perlia tells the model (its system prompt), piece by piece. Add instructions of your own, such as “Keep it short”, and turn off the habits you do not like. The rules that protect people can be read, but not turned off. |
| 🔎 **Find a chat again** | Chats are saved. You can reopen them, search them for a word, correct a question or redo an answer. |
| 📌 **Keep it at hand** | If you like, Perlia opens with Windows and stays near the clock when you close its window. It uses the graphics card only when needed, then releases it after a delay you choose. |
| 🌍 **In your language** | English, French, Dutch, German and Spanish. Light or dark theme. |
| 🔄 **Stay up to date** | When a new version comes out, one button installs it and reopens the window on what is new. Nothing is installed without your click. |

### Look behind the scenes

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-scenes-en-dark.png">
  <img src="../assets/perlia-scenes-en-light.png" alt="The Behind the scenes panel: chat memory, speed of the answer, and time spent reading, thinking and writing" width="270" align="right">
</picture>

A panel on the right of the window, which you can fold away, shows what the model is doing:

- how much of the chat memory is used;
- the speed of the answer, live;
- the time spent reading, thinking and writing;
- the tools and connections used;
- **what left the PC**, if anything did.

**Carry on a long chat.** When its memory is almost full, the model can summarize the beginning to make room. Nothing disappears from the screen, and you can read the summary, correct it or undo it.

**Set how much it thinks.** The model can think for more or less time before answering. You choose under the question box.

<br clear="right">

## What you need

| Item | Minimum |
|---|---|
| **System** | Windows 11 |
| **Graphics card** | Vulkan 1.3 with an up-to-date driver, at least 8 GB of memory, 16 GB recommended |
| **RAM** | 16 GB |
| **Disk** | An SSD, with about 47 GB free for the model and its DFlash2 accelerator, 6.2 GB to create pictures, 2.4 GB more to edit them, 0.4 GB for dictation, 0.7 GB for a natural voice and 0.2 GB for calculations |

Before downloading the model, Perlia tests the card and warns you if it is not suitable.

| Radeon RX 7800 XT | Writing speed |
|---|---|
| With its full 16 GB | about 60 to 85 tokens per second |
| Limited to the room of a 12 GB card | about 45 to 57 |
| Limited to the room of an 8 GB card | about 30 to 40 |

A real smaller card also computes more slowly.

Perlia keeps on the disk the instructions that the engine has already read. From the second start on, once the model is loaded, the answer begins in less than 2 seconds instead of 3 to 20, depending on the tools turned on.

> [!NOTE]
> **This is a trial version.** The window has only been tried on one machine: Radeon RX 7800 XT 16 GB, 16 GB of RAM, Windows 11. The engine alone has also [worked for someone else](https://github.com/dialectmaterial/extensa/issues/25), on a Radeon RX 6950 XT 16 GB. Other cards may work, with no guarantee. If you try yours, [tell us how it goes](https://github.com/ulrikadam/perlia/issues), even if all is well.

## Install

1. Download `Perlia-Setup-….exe` from the [latest release](https://github.com/ulrikadam/perlia/releases/latest) and run it. It installs for your account only, without administrator rights.
2. The installer is not signed: Windows may show “Windows protected your PC”. If the file does come from the page above, click “More info”, then “Run anyway”.
3. Open Perlia and click “Download the model” (44 GB). You can pause it or close the window: the download then resumes almost where it stopped. If you already have the model, give its folder with “I already have the model”.
4. Ask your question. The Help page explains the rest.

## Your data

- **On the PC.** The model is downloaded once, from Hugging Face, and so are the dictation, natural voice and image models if you use them. Python comes from python.org and pypi.org if you turn on calculations and the tools of the electronic boards from arduino.cc, micropython.org, GitHub or the site of their authors if you program one. The tool for Android devices comes from Google. After that, without web search, the browser, an Android device, an MCP connection or a program that you allow, your chats do not leave the PC.
- **New versions.** When it opens, Perlia only asks GitHub whether there is one, which you can turn off in Settings. Like any website, GitHub then sees your Internet address.
- **Web search.** If you turn it on, the words searched for and the addresses read go to the Parallel service (parallel.ai) and are shown above the answer.
- **MCP connections.** A connection receives what the window shows you before you approve, or above the answer in automatic mode. If it is a program, it has the same rights as you on the PC.
- **Browser.** If you turn it on, the sites opened receive what the model writes in them, as if you had written it. The separate window keeps its cookies on this PC, and a button erases them, as does uninstalling Perlia. Your own Chrome is only connected if you ask for it in Settings; this connection then gives access to that whole Chrome, even though Perlia uses only one tab in it.
- **Android device.** The model reads the screen on this PC. If a web search or a connection could then carry a part of it away, Perlia asks you first. What it does in an application, such as sending a message, leaves through that application. To take back your approval of a PC, touch “Revoke USB debugging authorizations” in the developer options of the device.
- **Google services.** The model reads your emails and files on this PC. Google only sees the requests, such as a search in your emails. The access key is kept encrypted on the PC, and “Sign out” deletes it.
- **Programs of the model.** They have the same rights as you on the PC, and the Internet. Perlia shows them before running them, except a simple calculation. Settings, “Programs”, can keep them in a closed box, without Internet and on copies. Those of the model without guardrails always stay there.
- **Your chats** are kept unencrypted in `%LOCALAPPDATA%\perlia`.
- **What Perlia remembers for you** is a list of sentences, kept in the same folder and unencrypted too. The model receives it with your questions. A word of it may leave with a web search if the question needs it, such as your town for the weather.
- **Your instructions** are a text file in the same folder, unencrypted. The model receives them with each question. Do not put a password in them.
- **Instructions read.** To answer sooner after a start, Perlia also keeps in that folder what the engine has read of its instructions (512 MB at most), with the name of the open folder and the list of tools, but no chats. A setting turns this off and erases these files.

## Questions

<details>
<summary><b>Is it free?</b></summary>

Yes. Perlia is open-source software under the Apache 2.0 license, like the model it downloads. The optional model without guardrails has its own license (see below). There is no account to create and no subscription. An account is only used if you link an online service, such as Gmail.
</details>

<details>
<summary><b>Does it work offline?</b></summary>

Yes, once the model is downloaded. Only web search, the browser and connections to online services need the Internet.
</details>

<details>
<summary><b>What about NVIDIA cards?</b></summary>

Perhaps, with a GeForce RTX 20 or newer and 8 GB of memory. The engine of Perlia [has worked on an RTX 5060 laptop card](https://github.com/dialectmaterial/extensa/pull/44), on Linux. Perlia itself has never been tried on an NVIDIA card.

**Do you have one?** Follow [this guide](../docs/NVIDIA_TEST.md) and tell us how it goes. To go as fast as possible on these cards, see the original engine instead, [Extensa](https://github.com/dialectmaterial/extensa), without the window of Perlia. GTX 10 and older cards are not suitable.
</details>

<details>
<summary><b>Can I trust the answers?</b></summary>

Not blindly. The model can be wrong or make things up. Image reading has only been tried on made-up images. The model can invent the very small details of a large image, and a few letters and digits of a scanned PDF can be misread: check what matters.
</details>

<details>
<summary><b>Does the model refuse some requests?</b></summary>

Yes. The usual model refuses what is dangerous or illegal. For adults who ask for it, Perlia can also download [Qwen4-35B-A3B-UNCENSORED-NVFP4](https://huggingface.co/dealignai/Qwen4-35B-A3B-UNCENSORED-NVFP4), a version modified by DealignAI that refuses almost nothing (44 GB more). Its answers can be dangerous, illegal, shocking or wrong.

This model is never chosen by default. Perlia shows a warning before downloading it and each time you choose it, at the bottom left of the window. A mark stays visible as long as it is in use. It has its own license, which is not an open-source one: personal use or use inside your company, but no service for other people, even a free one. Do not leave it within reach of a child.
</details>

<details>
<summary><b>Can I use it from another program?</b></summary>

Yes. While Perlia is running, its engine also answers programs on the same PC that speak the OpenAI or Anthropic API. The address to give them is in Settings. The Help page explains how to use it with Claude Code.
</details>

<details>
<summary><b>How do I report a problem?</b></summary>

The “Report a problem” button, on the Help and Log pages, prepares a report without personal data, which you read before sending it. You can also [write here](https://github.com/ulrikadam/perlia/issues), in English or in French.
</details>

## Build it yourself

<details>
<summary>Tools and commands</summary>

You need [Visual Studio 2022](https://visualstudio.microsoft.com/downloads/) with the C++ tools, Python 3, [Ninja](https://ninja-build.org/) and PCRE2 (for example `vcpkg install pcre2:x64-windows-static`).

In “x64 Native Tools Command Prompt for VS 2022”:

```bat
git clone https://github.com/ulrikadam/perlia.git
cd perlia
python configure.py --vulkan --pcre2-dir C:\vcpkg\installed\x64-windows-static
ninja
```

Run `build\Perlia.exe`. It must stay next to `extensa.exe`, the engine.

To make the model slip fewer English words into other languages, put the two files `adapter_config.json` and `adapter_model.safetensors` of [LPFchan's fix](https://huggingface.co/LPFchan/Qwen4-35B-A3B-Multilingual-Fix-LoRA/tree/7aa8b663942e660f6b672b4584799778d4dac50c/peft) (18.5 MB) in `build\Qwen4-35B-A3B-Multilingual-Fix-LoRA`.

Dictation needs a `build\dictation` folder: copy into it `parakeet-cli.exe`, `parakeet.dll` and the `ggml*.dll` files of `whisper-bin-x64.zip`, from [release b5907 of whisper.cpp](https://github.com/ggml-org/whisper.cpp/releases/tag/b5907). Add `msvcp140.dll`, `vcruntime140.dll`, `vcruntime140_1.dll` and `vcomp140.dll`, found in `VC\Redist\MSVC` of Visual Studio. Without this folder, the “Dictate” button does not appear.

Natural voices need a `build\voice` folder: copy into it `pocket-tts.exe` from `pocket-tts-4.0.1-x86_64-pc-windows-msvc.zip`, in [release 4.0.2 of Pocket TTS](https://github.com/kyutai-labs/pocket-tts/releases/tag/v4.0.2). Without this file, Perlia only offers the voices of Windows.

Creating pictures needs a `build\pictures` folder: copy into it `sd-cli.exe`, `stable-diffusion.dll` and the `ggml*.dll` files of `sd-master-d0c29f3-bin-win-vulkan-x64.zip`, from [release master-1348-d0c29f3 of stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp/releases/tag/master-1348-d0c29f3). Add the same four files of Visual Studio, and `msvcp140_codecvt_ids.dll`. Without this folder, the “Pictures” settings do not appear.

[Inno Setup](https://jrsoftware.org/isinfo.php) 6.7 then makes an installer with `ISCC.exe /DPcre2Dir=<PCRE2 folder> tools\installer\Perlia.iss`.

</details>

## Where Perlia comes from

The engine is [Extensa](https://github.com/dialectmaterial/extensa), created by dialectmaterial for NVIDIA cards. Perlia adds a Vulkan engine for AMD cards and the Windows app. The name Extensa is kept inside the engine, so that improvements of the original project can still be merged.

Perlia is an independent project, neither made nor endorsed by dialectmaterial. For a problem with Perlia, write here and not on the Extensa project.

Its name stands for the French **P**rogramme d’**É**change, de **R**édaction et de **L**ecture par **I**ntelligence **A**rtificielle: a program to talk, write and read with artificial intelligence.

- [Extensa engine documentation](../README.md)
- [Details of the AMD port and measurements](../PORTAGE_AMD_VULKAN.md), in French

Developed with the help of Claude Code.

## License

[Apache 2.0](../LICENSE), like Extensa. The authors and the works used are listed in [NOTICE](../NOTICE).

When it first opens, Perlia shows its terms of use, which stay available in Help. They say in plain words what it does and does not guarantee and what remains your responsibility, and take nothing away from this license.

The model is [Qwen4-35B-A3B](https://huggingface.co/Qwen/Qwen4-35B-A3B), by the Qwen team of Alibaba Cloud. Perlia downloads the [compressed version by RadixArk](https://huggingface.co/RadixArk/Qwen4-35B-A3B-NVFP4) and [DFlash2](https://huggingface.co/RadixArk/Qwen4-35B-A3B-Dflash2), their small model that speeds up the answers.
