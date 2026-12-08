<img src="./Icons/HorsingAroundTextLogo.png" width="300" />

Horsing Around is a 2D top-down action roguelike game that supports two-player co-op over a local network. The game was developed as a group project during a six-week Low-Code/No-Code course for ICT engineering students at Turku University of Applied Sciences (TUAS).


**It started with the image on the left...**
<p>
<a href="./Icons/Idea.webp">
  <img src="./Icons/Idea.webp" height="250" />
</a>
<a href="./Icons/Concept.webp">
  <img src="./Icons/Concept.webp" height="250" />
</a> 
</p>

**While others in our group laughed at how unexpected and absurd the image was, one of our group members used it to generate the image on the right. We decided to start ideating and building based on that. What you find in the ZIP files below is what it turned in to.**

## Getting Started

Version **1.0.0-beta.2**. Choose your platform and extract the ZIP before launching the game.

| Operating system | Architecture | Download | Launch |
| --- | --- | --- | --- |
| Windows | x64 (Intel / AMD) | [Download ZIP](https://github.com/ItsComboz/TurkuAMK-LCNC-project/raw/refs/heads/main/Install/HorsingAround-v1.0.0-beta.2-windows-x64.zip) | `HorsingAround.exe` |
| Linux | x64 (Intel / AMD) | [Download ZIP](https://github.com/ItsComboz/TurkuAMK-LCNC-project/raw/refs/heads/main/Install/HorsingAround-v1.0.0-beta.2-linux-x64.zip) | `./HorsingAround.x86_64` |
| macOS | Universal: Intel x64 + Apple Silicon ARM64 | [Download ZIP](https://github.com/ItsComboz/TurkuAMK-LCNC-project/raw/refs/heads/main/Install/HorsingAround-v1.0.0-beta.2-macos-universal.zip) | `HorsingAround.app` |

## The Game's Premise

A construction site has been set up on a meadow inhabited by wild horses.

You play as the wild horse(s) who infiltrated the construction site and brought down a building's ceiling slab in an attempt to drive away the construction workers.

However, things didn't quite go according to plan. Your escape route is blocked, and the enraged construction workers have begun their chase. You now have to defeat them and their boss to clear an escape route...

Fortunately, you are armed with a massive sledgehammer!

</br>

## Technologies and Tools

### Tools we used

<table>
  <tr>
    <td align="center" width="140"><a href="https://git-scm.com/"><img src="./Icons/Tools/git.svg" width="48" height="48" /><br />Git</a></td>
    <td align="center" width="140"><a href="https://github.com/"><img src="./Icons/Tools/github.svg" width="48" height="48" /><br />GitHub</a></td>
    <td align="center" width="140"><a href="https://code.visualstudio.com/"><img src="./Icons/Tools/vscode.svg" width="48" height="48" /><br />VS Code</a></td>
    <td align="center" width="140"><a href="https://unity.com/"><img src="./Icons/Tools/unity.svg" width="48" height="48" /><br />Unity</a></td>
  </tr>
  <tr>
    <td align="center"><a href="https://www.microsoft.com/en-us/microsoft-teams/group-chat-software"><img src="./Icons/Tools/microsoftteams.svg" width="48" height="48" /><br />Microsoft Teams</a></td>
    <td align="center"><a href="https://www.canva.com/en_gb/"><img src="./Icons/Tools/canva.svg" width="48" height="48" /><br />Canva</a></td>
    <td align="center"><a href="https://www.python.org/"><img src="./Icons/Tools/python.svg" width="48" height="48" /><br />Python</a></td>
    <td align="center"><a href="https://learn.microsoft.com/en-us/powershell/"><img src="./Icons/Tools/powershell.svg" width="48" height="48" /><br />PowerShell</a></td>
  </tr>
  <tr>
    <td align="center"><a href="https://openai.com/chatgpt/overview/"><img src="./Icons/Tools/openai.svg" width="48" height="48" /><br />ChatGPT</a></td>
    <td align="center"><a href="https://openai.com/codex/"><img src="./Icons/Tools/openai.svg" width="48" height="48" /><br />Codex</a></td>
    <td align="center"><a href="https://github.com/features/copilot"><img src="./Icons/Tools/copilot.svg" width="48" height="48" /><br />GitHub Copilot</a></td>
    <td align="center"><a href="https://gemini.google/about/?hl=en"><img src="./Icons/Tools/gemini.svg" width="48" height="48" /><br />Gemini</a></td>
  </tr>
</table>

### Tech stack

| Area | Technologies |
| --- | --- |
| Engine | [Unity 6.6](https://docs.unity.com/en-us/engine/6000.6/manual) — editor version `6000.6.4f1` |
| Gameplay | [C#](https://learn.microsoft.com/en-us/dotnet/csharp/), [Mono scripting backend](https://docs.unity.com/en-us/engine/6000.6/manual/programming-environment/scripting-backends/mono) |
| Rendering | [Universal Render Pipeline 17.6](https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.6/manual/index.html), ShaderLab / HLSL shaders, pixel-grid rendering, [Particle System](https://docs.unity3d.com/6000.6/Documentation/Manual/ParticleSystems.html) |
| World and collision | [Unity Tilemap](https://docs.unity3d.com/6000.6/Documentation/Manual/Tilemap.html), procedural C# map generation, [2D physics](https://docs.unity.com/en-us/engine/6000.6/manual/unity2d/2d-physics) |
| Animation | [SpriteRenderer](https://docs.unity3d.com/6000.6/Documentation/Manual/class-SpriteRenderer.html), directional sprite frames and C# animation controllers |
| Input | [Unity Input System 1.20](https://docs.unity3d.com/Packages/com.unity.inputsystem@1.20/manual/index.html) |
| Interface | [Unity UI (uGUI) 2.6](https://docs.unity3d.com/Packages/com.unity.ugui@2.6/manual/index.html), [TextMesh Pro](https://docs.unity3d.com/Packages/com.unity.textmeshpro@3.0/manual/index.html) |
| Audio | [Unity Audio Mixer](https://docs.unity3d.com/6000.6/Documentation/Manual/AudioMixer.html), AudioSource, DSP scheduling |
| Co-op | [Unity WebRTC 3.0](https://docs.unity3d.com/Packages/com.unity.webrtc@3.0/manual/index.html), P2P data channels, SDP / ICE signaling, JSON messages |
| Asset processing | [Python](https://www.python.org/), [Pillow](https://pillow.readthedocs.io/en/stable/), [NumPy](https://numpy.org/), [SciPy](https://scipy.org/) |
| Builds and version control | [PowerShell](https://learn.microsoft.com/en-us/powershell/), Unity BuildPipeline, ZIP packaging, [Git](https://git-scm.com/), [Git LFS](https://git-lfs.com/) |
| Validation | [.NET 10](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-10/overview) protocol tests and Unity Play Mode integration tests |

</br>

## Audio assets

Most audio clips are from Pixabay and use [Pixabay Content License](https://pixabay.com/service/license-summary/).
### Creators

| Audio | Creators and contributors |
| --- | --- |
| Music | [Cyberwave-Orchestra](https://pixabay.com/users/cyberwave-orchestra-23801316/) |
| Ambience | [jayjay86](https://freesound.org/people/jayjay86/), [qubodup](https://freesound.org/people/qubodup/) |
| Player sounds | [DRAGON-STUDIO](https://pixabay.com/users/dragon-studio-38165424/), [shadoWisp](https://freesound.org/people/shadoWisp/), [cartoon_music (recording)](https://pixabay.com/sound-effects/film-special-effects-horse-snort-533214/) |
| Enemy sounds | [Vinodadora](https://pixabay.com/users/vinodadora-30315691/), [micahlg](https://freesound.org/people/micahlg/), [elynch0901](https://freesound.org/people/elynch0901/), [HighPixel](https://freesound.org/people/HighPixel/), [reg7783](https://freesound.org/people/reg7783/), [konpeito_sound](https://pixabay.com/users/konpeito_sound-46797531/), [Universfield](https://pixabay.com/users/universfield-28281460/), [Yodguard](https://pixabay.com/users/yodguard-12455005/), [DRAGON-STUDIO](https://pixabay.com/users/dragon-studio-38165424/) |
| Projectile sounds | [floraphonic](https://pixabay.com/users/floraphonic-38928062/), [SoundReality](https://pixabay.com/users/soundreality-31074404/), [DRAGON-STUDIO](https://pixabay.com/users/dragon-studio-38165424/) |
| Interface and stage sounds | [Johnnyfarmer](https://freesound.org/people/Johnnyfarmer/), [jawbutch](https://freesound.org/people/jawbutch/), [floraphonic](https://pixabay.com/users/floraphonic-38928062/), [the1957files](https://pixabay.com/users/the1957files-55721178/), [ROHHSADOTCOM](https://pixabay.com/users/rohhsadotcom-52149831/) |
| Item pickup sounds | [OxidVideos](https://pixabay.com/users/oxidvideos-37598254/), [Kinoton](https://freesound.org/people/Kinoton/), [Universfield](https://pixabay.com/users/universfield-28281460/), [floraphonic](https://pixabay.com/users/floraphonic-38928062/), [reg7783](https://freesound.org/people/reg7783/), [Freesound Community](https://pixabay.com/users/freesound_community-46691455/), [Christopherderp](https://freesound.org/people/Christopherderp/), [Yodguard](https://pixabay.com/users/yodguard-12455005/), [freakinbehemoth](https://freesound.org/people/freakinbehemoth/) |

Slab Mihail's jump attack voice-line recordings comes from a [YouTube video](https://www.youtube.com/shorts/1nR4HJCZWRI) uploaded by [hp ht](https://www.youtube.com/@hpht9437).

</br>

## Licence

Source code is licensed under the [Apache License, Version 2.0](./LICENSE). Audio assets retain their individual licenses.
