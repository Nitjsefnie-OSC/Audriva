# Positioning

This page keeps the product story consistent across the README, releases, issues and launch posts. It uses April Dunford's positioning method and is meant to be reused, not rewritten for every post.

## One-line pitch

Play audio from your paired phone on your PC, mixed with whatever else is running. No virtual audio driver, admin rights, telemetry or NuGet packages.

## Positioning

- **Competitive alternatives:** a virtual audio cable (VB-Cable, VoiceMeeter and similar tools), a Bluetooth aux adapter, streaming audio through another device, or keeping phone audio on the phone.
- **Unique attributes:** receives Bluetooth A2DP through native Windows `AudioPlaybackConnection`; no kernel or virtual audio driver; no admin rights; no telemetry or network access; no NuGet packages; input gain for the phone's hidden A2DP SNK capture level; MIT source.
- **Value:** hear phone audio through the PC's normal output alongside PC sound without installing a virtual audio device or running a background service.
- **Best-fit users:** Windows 10/11 x64 users whose Bluetooth adapter supports A2DP sink and who want phone audio in their PC mix while gaming, streaming, studying or working.
- **Market category:** Bluetooth audio relay for Windows.

### Points of parity, difference and proof

- **Points of parity (POP):** connects a paired phone, shows clear status, adjusts the phone stream's level, mutes it, and plays through the normal Windows output.
- **Points of difference (POD):** no virtual driver, no admin rights, no background service, no telemetry, no NuGet packages; native WinRT and Core Audio APIs; small WinForms app; open source.
- **Reason to believe (RTB):** public source code, MIT license, CI and CodeQL, 93 Python static checks and 89 PowerShell checks (88 static checks plus the unit-test run, covering 20 tests), SHA-256 release hashes, issue tracker and hardware compatibility table.

## Wedge and category entry points

Lead with one job:

> When I want to hear my phone's audio through my PC while I'm gaming, watching or working, I want it mixed with PC sound without installing a virtual audio cable.

Phrases to answer directly in docs, FAQ and launch copy (use one per asset, not all at once):

- play phone audio through PC speakers
- phone as PC audio source
- Bluetooth A2DP sink on Windows
- virtual audio cable alternative
- mix phone audio with PC sound

## Who it is for, and who it is not for

Audriva is for:

- Windows 10/11 x64 users with a Bluetooth adapter that supports A2DP sink.
- People who already play audio on a PC and want their phone's audio in the same mix.
- Users who cannot or do not want to install a kernel driver, virtual audio cable or admin-level service.

It is not for:

- Adapters that only work as a Bluetooth source.
- Multiple phones mixed at once (Audriva handles one phone at a time).
- Audio routing, equalizers or per-app mixing beyond the phone stream.
- macOS, Linux or ARM64.
- Anyone who needs a signed binary right now; code signing is still pending.

## Voice

- Plain, specific and honest about limits. Say what was tested and what was not.
- Short sentences, active voice, second person in user docs.
- Use terms such as phone audio, PC sound, mixed, native Windows APIs, Input gain and A2DP sink.
- Avoid words such as seamless, unlock, elevate, revolutionary, supercharge, game-changing and best-in-class.
- Do not call the project production-ready while it is tested on one hardware setup and the release binary is unsigned.

## Distinctive brand assets

Keep these consistent across the README, social preview, release notes and posts:

- Alien-with-headphones app icon.
- Deep-universe sky with the Sun/Saturn toggle.
- Near-black #05070C and charcoal #1E1E1E, with restrained cyan (#8FD8F2) and Saturn gold (#E2B15F) accents.
- Segoe UI Variable and Cascadia Mono.
- The 3D overview render: phone waveform into the Audriva window, then one mixed signal out to a speaker.
- Quiet status copy such as `Hidden in the tray.` and `Timed out opening stream. Try reconnecting.`

The name **Audriva** is a working name. It has not had formal trademark clearance; similar-sounding marks exist in software and audio categories, so get legal advice before a commercial launch or printed branding.
