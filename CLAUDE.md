# CLAUDE.md

## Project
monoeq is an invisible Windows 11 audio enhancer: noise reduction, echo cancelling and automatic levelling for the microphone, EQ for the headset, with switchable profiles for each. `monoeq.exe` only writes config, through a small black and white popup in the style of MonoClip. No main window, no tray icon, no idle process. The planned engine is unmodified Equalizer APO, kept out of the user's sight, but its DRM side effect is not acceptable and not solved: read `vault/open-questions.md` before any engine work. Spec: `vault/spec.md`. Status: `vault/status.md`.

## Working style
- **Replies:** answer first, in short plain sentences or fragments, with no filler, recap or pleasantries, and keep every fact, number, warning and "not" exact. Code, commits and vault notes use normal prose.
- **Code:** be a lazy senior developer: read the affected code first, then make the smallest complete change, preferring existing code, the standard library and installed dependencies over new code, without cutting validation, error handling or the one test that non-trivial logic needs.
- These two lines are the whole rule. Do not load the caveman or ponytail skills for this project.
- **New session per task:** end every finished task with a one-line reminder to start a new session for the next task. If a message is unrelated to the current task, say so before starting.

## Knowledge vault
`vault/` is the project memory (plain Markdown, also opens in Obsidian).
- Start of a task: read `vault/_index.md`, then only the notes the task needs.
- End of a task: update the notes it changed, and `vault/status.md`. Add each decision to `vault/decisions.md` as one dated line.
- Settled decisions stay settled unless the user reopens them. Never present an assumption as a decision.
- Do not record what the code or git already shows. The repo is public: no device names, GUIDs, personal paths or other private data.

## Rules that are easy to break
- The mic chain runs in `audiodg.exe` on a real-time thread: no allocation, locks, file access or logging in the process callback, and a panic must never reach the host.
- Never pass an imported EQ file through to the engine. Parse it and write out only known filters, because a raw `VSTPlugin:` or `Include:` line can load any DLL into the audio engine.
- Never overwrite config the user wrote. An official Equalizer APO install and its config are the user's: import from them, never change them.
- Never show the name or windows of Equalizer APO in the app. Its licence and source notice still ship in the licence file.
- Do not restart the audio service, install drivers or change audio devices on the user's PC without asking first.
