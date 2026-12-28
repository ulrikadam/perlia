# Trying Perlia on an NVIDIA card

[Français](NVIDIA_TEST.fr.md) · **English**

On Windows, Perlia has only been tried on AMD cards so far. We are looking for someone with a GeForce RTX to see how it goes. There is nothing to program: install it, ask a few questions, send a report.

## What we know

- **The engine has already run on an NVIDIA card**, on Linux: the author of Extensa [passed all its tests](https://github.com/dialectmaterial/extensa/pull/44) on an 8 GB RTX 5060 laptop card. The model writes about 20 tokens per second there with DFlash2.
- **Perlia itself has never been tried on NVIDIA**: neither the window, nor the creation of pictures, nor the engine on Windows. It may not start.
- **It is slower than the NVIDIA engine of Extensa.** Perlia uses Vulkan, which both AMD and NVIDIA cards understand. [Extensa](https://github.com/dialectmaterial/extensa) uses CUDA, which is much faster on these cards. The test will tell whether Perlia is usable, not whether it is the fastest.

## What you need

| Item | Minimum |
|---|---|
| **Graphics card** | GeForce RTX 20, 30, 40 or 50, with 8 GB of memory or more |
| **Driver** | The latest one from NVIDIA. CUDA is not needed |
| **System** | Windows 11 |
| **RAM** | 16 GB |
| **Disk** | An SSD with 47 GB free |

GTX 10 cards are not suitable: they lack a type of calculation, FP16, that the engine needs.

## The test

1. Install the latest NVIDIA driver, then close the games and programs that use the card.
2. Install Perlia from the [latest release](https://github.com/ulrikadam/perlia/releases/latest). The installer is not signed: if Windows shows a warning, click “More info”, then “Run anyway”.
3. Open Perlia. Before the download, it tests the card: **write down what it says**. If it says that the card is not suitable, stop there and send the report: that already helps.
4. Click “Download the model” (44 GB).
5. Ask a short question, such as “Explain what a black hole is”. Is the answer correct, without strange words?
6. Ask for a long text, such as “Write a two-page story”. The panel “Behind the scenes”, on the right (Ctrl+I), shows the speed.
7. Attach a long document with nothing private in it, twenty pages or more, and ask for a summary. This is the step that works the card hardest. Did the screen freeze or go black?
8. Attach a photo with nobody in it and ask what it shows.
9. Optional: in Settings, “Pictures”, turn on the creation of pictures (6.2 GB), then ask “Create a photo of a lighthouse in a storm”.

You can stop at any step.

## What to send

Do it **right after the test, without closing Perlia**: the speeds are in the messages of the engine, which Perlia forgets when it is closed.

1. Stop the engine, at the bottom left: the report can then test the card.
2. On the Help page, click “Report a problem”, even if all is well.
3. Write which step you reached and what did not work.
4. Read the report again. It holds the name of the card, its driver, the processor, the memory, your settings and the messages of the engine. It holds neither your chats, nor your documents, nor the names of your folders.
5. Click “Copy and open the page to report”, give a title such as “Test on RTX 4070” and paste. It takes a GitHub account, which is free. The message is public.

## To remove everything

Uninstall Perlia in the settings of Windows. At the end, a message names the folder of the model, which stays on the disk: delete it to get the space back.
