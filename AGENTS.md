# Extensa — Contributor & Agent Guide

> Changed by the Perlia project in 2026. Perlia is the Windows program in `tools/launcher/` plus the Vulkan backend. The engine keeps the name Extensa in its code, its files and its `EXTENSA_*` variables, so that upstream changes can still be merged. The page shown on GitHub is `.github/README.md`, in French, and `.github/README.en.md` is the same page in English: change both together; `README.md` is the one of the engine.

## Principles
- **Zero Python at runtime:** Single native C++20 + CUDA binary built via `python3 configure.py && ninja`.
- **Raw safetensors first:** Never require proprietary repacking; load Hugging Face safetensors directly (with optional on-load FP8 dense packing for 8 GB VRAM).
- **Qwen4-MoE-first, compile-time model selection:** `qwen4_moe` is the sole model target. `--models=...` selects model sources and defines at configure time; there is no virtual dispatch inside the token loop.
- **TigerStyle discipline:** Release-active invariants (`EXTENSA_ASSERT`), explicit memory arenas, zero hidden allocations in hot paths.

## Build & Test
- Configure: `python3 configure.py --models=qwen4_moe` (auto-detects CUDA and GPU architecture `sm_61`–`sm_120a`, or pass `--cuda-arch=89 --portable`).
- Build: `ninja` (produces `./build/extensa` and `./build/extensa-test`).
- Experimental backends are opt-in at configure time and OFF by default: `--enable-npu-vision` (Intel NPU vision via OpenVINO C API, `vision_npu.cpp`) and `--enable-vk-igpu` (Vulkan iGPU NVFP4 MoE co-processor, `vk_igpu_nvfp4.cpp`). Vulkan iGPU has Linux CI compile coverage; neither backend has CI hardware coverage.
- Unit tests: `./build/extensa-test` (CPU-only subset: `./build/extensa-test --cpu-only`). Test temp paths are isolated per PID, so `--cpu-only` is safe to run concurrently across worktrees.
- Real-model sanity checks (requires GPU + local `Qwen4-35B-A3B-NVFP4` directory):
  - `./build/extensa inspect <model_dir>`
  - `./build/extensa tokenize <model_dir> --prompt "Write a Python function to merge two sorted linked lists."`
  - `./build/extensa load-test <model_dir>`

## Source Map
One row per file or directory; public headers mirror `src/` under `include/extensa/`. Model code is compiled only for the models passed to `--models=`.

| Path | Owns |
|---|---|
| `src/main.cpp` | CLI entry: `inspect`, `tokenize`, `load-test`, `generate`, `dump-logits`, `serve`, `setup`, `--help`, `--version` |
| `src/main_vulkan.cpp` | CLI entry of the CUDA-free `--vulkan` build: `generate`, `serve`, `tokenize` |
| `src/core/` | Shared runtime: safetensors loader, device memory arenas (`memory.cu`), expert store (RAM/mmap), `io_uring`/IOCP NVMe reads, radix prefix cache, JSON |
| `src/core/agent_setup.cpp`, `include/extensa/core/agent_setup.hpp` | Zero-dependency `extensa setup` CLI helper (`pi`, `omp`, `claude-code`, `codex`, `opencode`; dry-run, atomic `0600` apply, conflict guard, check, uninstall) |
| `src/ops/` | Shared CUDA/CPU compute plus Qwen4-specific kernels, grouped below |
| `src/ops/gemv_q6.cu` | Q6 decode GEMV: single/batch-8 tensor-core GEMVs, gather, fused GDN/QSA input projections, `hc` down/up Q6 paths |
| `src/ops/gemv_q6_lmhead.cu` | Q6 `lm_head`: argmax/top-k, bit-plane repack and registry, screened `lm_head` |
| `src/ops/gemv_moe_nvfp4_decode.cu` | NVFP4 MoE expert GEMVs for decode (small token counts) |
| `src/ops/gemv_moe_nvfp4_prefill.cu` | NVFP4 grouped MoE prefill kernels (N=32 direct-FP16 path plus tier-2 `n64`/`n128` FP4 tensor-core kernels) |
| `src/ops/gemm.cu` | `BlasContext`: cuBLAS/`cublasLt` BF16 and FP8 GEMMs, Q6/FP8/MXFP8 dequant, `sm_61`/`sm_75` workspaces |
| `src/ops/gemm_blackwell.cu` | Blackwell prefill accelerators: L2 discard, `QMMA.SF` FP8 dense GEMM, grouped NVFP4 prefill |
| `src/ops/gemv_fp8_bf16.cu`, `gemv_dense_nvfp4.cu` | FP8/BF16 dense GEMVs; fused NVFP4 shared expert |
| `src/ops/gemv_sm61.cu` | Pascal (`sm_61`) INT8 fallback kernels |
| `src/ops/cpu_nvfp4.cpp` | `CpuNvfp4Pool`: hybrid CPU expert worker pool, stage dispatch, decode/prefill miss execution |
| `src/ops/cpu_nvfp4_kernels.cpp` | CPU topology discovery and pinning, spin/low-power wait knobs, SC6 scale packing and expert scale flags |
| `src/ops/fp8_pack.cu` | On-load FP8 dense packing |
| `src/ops/vk_igpu_nvfp4.cpp`, `shaders/` | Experimental Vulkan iGPU MoE path (built only with `--enable-vk-igpu`) |
| `src/models/qwen4_moe/` | Qwen4 MoE model (primary target), grouped below |
| `src/models/qwen4_moe/engine_init.cpp` | `Qwen4Engine::init`/`reset`/`release`: VRAM layout, PLE cache sizing, KV pages, NVMe spill |
| `src/models/qwen4_moe/engine_prefill.cpp` | `forward_prefill_gpu`: megabatch plan, prefill VRAM layout, MoE split between GPU and CPU |
| `src/models/qwen4_moe/engine_prefill_cache.cpp` | `prefill_cached`, prefix lookup, `forward_batch`, multimodal prefill and image encoding |
| `src/models/qwen4_moe/engine_decode.cpp` | `forward_token`/`forward_chunk`, `resolve_and_run_moe`, hyper-connection reads |
| `src/models/qwen4_moe/engine_decode_spec.cpp` | `speculative_step` and verify-state rollback |
| `src/models/qwen4_moe/engine_cache.cpp` | Prefix logit cache, disk prefix cache, round promotions, PLE fetch cache |
| `src/models/qwen4_moe/decode_graph.cpp` | `DecodeGraphManager`: per-layer CUDA graph capture/replay (`DecodeGraphKey` in `decode_graph.hpp`) |
| `src/models/qwen4_moe/ops_qsa_indexer.cu` | QSA decode indexer: key append, top-k select (radix/GVR), verify tail snapshot |
| `src/models/qwen4_moe/ops_qsa_decode.cu` | QSA decode attention: Q/K/V prep with RMSNorm + partial RoPE into INT8/INT4 KV, gated GQA decode, branch KV compaction |
| `src/models/qwen4_moe/ops_qsa_prefill.cu` | QSA prefill: indexer key append/score/radix select, INT4 tensor-core windowed attention |
| `src/models/qwen4_moe/ops_gdn.cu` | Gated DeltaNet: conv, recurrent window, chunkwise WY prefill, state commit |
| `src/models/qwen4_moe/ops_hc_ple.cu` | Hyper-connections, MoE router, gated shared expert, PLE dequant/conv, argmax and repetition penalty |
| `src/models/qwen4_moe/dflash2.cpp`, `dflash2_ops.cu`, `spec_tree.cpp` | DFlash2 drafter and speculation trees |
| `src/models/qwen4_moe/weights.cpp`, `config.cpp`, `lora*.{cpp,cu}` | Weight loading/packing, config parsing, LoRA |
| `src/models/qwen4_moe/vk_layers.cpp`, `vk_model.cpp` | Decoder layers, sparse attention indexer, expert cache, DFlash2 drafter, vision encoder and full model on a discrete Vulkan GPU, no CUDA (built only with `--vulkan` or `--vulkan-test-only`) |
| `src/models/qwen4_moe/vk_read_ahead.hpp` | Reads the experts that the next layer will probably need from disk, on two threads (used by `vk_layers.cpp`) |
| `src/models/qwen4_moe/vk_engine.cpp` | Vulkan model behind the HTTP server: state snapshots, prefix reuse, system prompts kept on disk (`--prefix-cache-dir`, files of `radix_prefix_cache.cpp`), images, sampling (built only with `--vulkan`) |
| `src/models/qwen4_moe/vision.cpp`, `vision_ops.cu`, `vision_npu.cpp` | Vision encoder, image decoding and resizing (the `--vulkan` build uses only the latter two); `vision_npu.cpp` is built only with `--enable-npu-vision` |
| `src/server/` | OpenAI/Anthropic-compatible HTTP server (`http_server.cpp`), Anthropic protocol, tool calling, JSON grammar |
| `src/tokenizer/` | tiktoken-style BPE tokenizer (`tiktoken_bpe.cpp`, PCRE2) |
| `src/core/cache_paths.hpp` | Shared `extensa_cache_root()` & XDG warm-profile path builder (optional LoRA key, legacy fallback) |
| `tests/` | `extensa-test` sources: `test_main.cpp` (CLI/agent_setup/warm-path tests + registry), `test_core_server_{cache,protocol,serve}.cpp` (CPU-only), `test_qwen4_kernels_{phase,graph}.cpp` & `test_qwen4_phases_{vision_lora,decode,prefill,track}.cpp` (GPU parity), `test_prefill_qsa.cu` |
| `tools/` | Dev-only Python verification harnesses: `bench_ab.py` (A/B/B/A judge), `bench_suite.py` (chat + long-context suite, `suites/`), `eval_kld.py` (deterministic KLD + `p95`/`max` over `dump-logits`), `lora_eval_gate.py` (LoRA release gate) |
| `tools/launcher/` | Perlia, the Windows program that runs `extensa serve` and chats with it (C# 5, WPF; `build/Perlia.exe`). `Word.cs` and `Excel.cs` read, write and correct `.docx` and `.xlsx` files without Office. `Voice.cs` reads answers aloud and writes down speech with `parakeet-cli` of whisper.cpp, from `build/dictation/`. `Natural.cs` makes the natural voices with `pocket-tts` of Kyutai, from `build/voice/`, one model per language, downloaded if the user wants it; the voices of Windows serve otherwise. `Numbers.cs` writes numbers, dates and units in letters for them, in five languages. `Trial.cs` tries the web pages that the model writes, in a hidden browser without Internet. `Drawing.cs` turns the SVG drawings of an answer into pictures, in the same browser. `Picture.cs` creates photos and illustrations with Z-Image-Turbo and `sd-cli` of stable-diffusion.cpp, from `build/pictures/`; the engine lends it some video memory meanwhile (`POST /v1/memory`). `Retouch.cs` changes a picture in the same way with FLUX.2 klein 4B, never with the model without guardrails, and cuts out a subject from a green background that the image model has painted. `Programs.cs` runs commands and servers (PHP, Node, npm…) on this PC with the rights of the user, after their approval, and shows the site that they give. `Rewind.cs` copies the open folder before each of these programs, except the ones that stay open, and undoes what they changed there. `Python.cs` runs the Python programs that the model writes, in the same way, or in an AppContainer without Internet and on copies of the files: by a setting, and always for the model without guardrails, which never gets `run_command`; `Python.py` starts them; Python itself is downloaded if the user wants it. `Browser.cs` lets the model use Chrome or Edge through the DevTools protocol: a window apart with a profile of its own, or the user's own Chrome if they connect it by hand in the settings. It asks before each new site and before what may send or commit to something, and never pays nor fills in passwords; the names of the buttons that count are in its class `Guard`, in five languages. `Boards.cs` lets the model use the electronic boards plugged in by USB (Arduino, ESP32, Raspberry Pi Pico): it recognizes them, reads and writes on their serial port, and sends them programs, with `arduino-cli` (the one of Arduino IDE, or its own, downloaded if the user wants it) or through MicroPython; it asks before each program, and the model without guardrails never gets it. `Before.cs` keeps the program that a board holds before another one replaces it, read with avrdude or esptool, and puts it back when the user clicks. `Live.cs` shows live what a board writes, with a curve per value; `Watch.cs` watches it for hours, warns the user when a value passes a limit and records it in an Excel file. `Wifi.cs` asks for the Wi-Fi password in a field that the model never sees, keeps it encrypted and puts it in the program only while it is sent. `Wiring.cs` draws the wires to connect and refuses the ones that would damage something. `MicroPython.cs` installs the official MicroPython on an ESP32 or a Pico; the sha256 of each file is in `Firmware`. `Android.cs` lets the model use an Android phone, tablet or television through `adb` of Google (the one of the PC, or its own, downloaded if the user wants it): it reads the screen as text, touches and writes; it asks before each application and before what may send, call or erase, and never pays, fills in passwords nor opens a bank; the words that count are in its class `Handset`, in five languages, and the model without guardrails never gets it. `Questions.cs` shows the questions that the model asks before it makes a game or a program, with answers to click. `Remember.cs` keeps what the user asks Perlia to remember in all the discussions: a list on this PC, that the settings show. `Instructions.cs` holds what the model is told before each discussion, piece by piece: the settings show it, and the user adds instructions of their own or turns off the habits, never the rules that protect people. `Unguarded.cs` offers a second model that refuses almost nothing, only to who asks for it and after a warning. `Emoji.cs` draws emoji in color with Direct2D, which WPF cannot do, and the flags that Windows lacks. `Ahead.cs` starts the engine and reads what comes before the question while the user writes. `News.cs` tells what is new after an update: each release adds its news there. `Terms.cs` holds the terms of use, shown over the window before the first use and again when their date changes: change `Terms.Date` with their meaning, in the five languages. `Viewer.cs` shows the user the page that the model has just written, in a window of Chrome or Edge without Internet, or with it for a site that runs on this PC. `Tray.cs` keeps Perlia near the clock when its window is closed and opens it with Windows, if the user wants. `Account.cs` signs in to the MCP services that ask for an account (OAuth 2.1 in the browser). Built only with `--vulkan` on Windows |
| `tools/installer/Perlia.iss` | Inno Setup script of `build/Perlia-Setup-<version>.exe`; the version is the `AssemblyVersion` in `Launcher.cs`. Perlia updates itself from the file of this name in the latest GitHub release (`tools/launcher/Update.cs`) |
| `.github/workflows/` | `ci-linux.yml` (CUDA 12.8/13.1 + tool/env self-tests), `ci-windows.yml`, `release.yml` (tag-triggered draft Linux tarballs) |
| `scripts/` | `check_env_docs.py` (enforces `docs/ENV.md` parity with `EXTENSA_*` reads), `check_launcher_lang.py` (enforces `tools/launcher/Languages.txt` parity with the texts of the window, written in French through `Lang.T`) |
| `docs/` | `STABILITY.md`, `WINDOWS.md`, `ENV.md`, `HISTORY.md`, `SM61_DP4A_REPORT.md`, `NVIDIA_TEST.md` and `NVIDIA_TEST.fr.md` (how a volunteer tries Perlia on an NVIDIA card: change both together) (plus root `CONTRIBUTING.md`, `SECURITY.md`) |

## Verification & PR Hygiene
- Keep changes portable across `sm_61`, `sm_75`, `sm_86`, `sm_89`, `sm_120a`, Linux (`--asan --ubsan`), and Windows MSVC.
- Verify numerical fidelity with `tools/eval_kld.py` (`KLD <= 0.025` vs BF16 + INT8 KV gold) and paired speedups with `tools/bench_ab.py`.
- Keep commit messages clean without AI `Co-Authored-By:` or session trailers.
