# Building Horsing Around with AI

*A team perspective from Lehtinen (jortsupetterson), Laurila (ItsComboz), Kasviaho (Bonesi), Rönhovde (SebSeb), and Virtanen (PaniikkiB).*

Our boss, Slab Mihail, carries a hammer made from concrete and reinforcing bars. Across generated animation frames, the handle would change length, the concrete head would change shape, or the bars would point in unexpected directions. Producing another picture was easy. Getting a sequence that looked like one character holding the same weapon took considerably more work.

That problem captures much of our experience building **Horsing Around**, a Unity game developed for a Low-Code/No-Code course at Turku University of Applied Sciences. One or two wild horses fight their way through a construction site to clear an escape route. We used AI for graphics, animation, programming, debugging, audio searches, integration, and testing. It helped us attempt a substantial project, while repeatedly exposing the gap between a convincing individual result and a game whose parts work together.

We also used different tools. Lehtinen worked with GPT through ChatGPT and with Codex. Laurila used ChatGPT, Codex, and GitHub Copilot. Kasviaho used ChatGPT, Rönhovde used ChatGPT Plus and its GPT models, and Virtanen used GitHub Copilot. These experiences come from one shared project, with different tasks and working methods. They do not form a controlled comparison between products.

## Getting a first version into the game

AI was useful when we could describe a bounded behaviour and immediately try it. A moving enemy, a camera that followed the player, or an adjustable attack cooldown gave us something concrete to work with. Kasviaho found that explanations alongside generated C# helped him understand enemy movement, attacks, and knockback. Rönhovde valued understandable explanations of Unity errors and instructions he could follow step by step.

The map-generation log shows both the speed and the limitations of that first version. A detailed request produced a framework for ground tiles, borders, special areas, and enemy spawning. It initially selected only the first tile in a list rather than choosing randomly. A small follow-up correction fixed that behaviour. In another exchange, the assistant noticed an apparent mix-up between two map corners and asked for clarification. It could sometimes catch a mistake in our instructions as well as make its own.

The item system followed a less direct path. Early pickups could be collected without applying their effects correctly. Later, projectile upgrades replaced ordinary attacks when they were supposed to supplement them, and damage effects needed additional fixes. The log records a progression of working pieces and corrections as their interactions became more complicated. Generating the framework was only part of the task.

## Understanding the surrounding project

Access to existing files made coding agents especially useful. Laurila described Codex and Copilot as capable of following substantial project context, and Lehtinen used Codex to integrate systems, resolve merge conflicts, and build tools for repeated processing. The repository history records Laurila's map, item, and player-controller work, Kasviaho's enemy and boss work, Virtanen's ranged-enemy development, Rönhovde's animation work, and Lehtinen's extensive integration and finishing work. Those parts had to fit together after development on separate branches.

Context was also a recurring failure point. Kasviaho's assistant proposed a player-health dependency that did not yet exist and belonged to another team member's work. It also repeatedly suggested replacing whole scripts where smaller edits would have been sufficient. Rönhovde found that advice based on incomplete code could miss changes elsewhere in the project. Laurila reported having to repair player movement at least three times after other changes broke it.

There was a useful tension here. The health-system log describes an assistant updating the enemy attack code without being explicitly asked, correctly connecting two related features. Elsewhere, unrequested changes created confusion or regressions. We wanted the tools to recognise dependencies, but we still needed control over the scope of a change.

Our working instructions became more specific about which files to inspect, which implementation was current, and which behaviours had to survive a merge. We also asked for important tuning values to remain accessible in Unity's Inspector. This made later adjustments easier without requiring another round of code generation.

## Keeping a character consistent

Image generation was productive for exploring the game's construction-site setting and producing candidate assets. It became much less dependable when each image had to match the previous one.

Several team members described the same problems: changing proportions, inconsistent style, unexpected camera angles, and difficulty making a small edit without changing something else. Virtanen found that style and size could shift between requests despite instructions to preserve them. Laurila sometimes received essentially the same image again, or a substantially different image, when asking for a variation.

Animation made those inconsistencies conspicuous. A head that changed size between frames appeared to pulse. Legs changed thickness, parts of characters became transparent, and weapons stopped looking like the same object. Lehtinen's Slab Mihail log describes repeated difficulty getting alternating footsteps and missing attack poses. Some death sequences were easier to generate than walking or attacking, so even within animation the results varied by task.

More detailed prompting did not reliably solve this. We often generated alternatives, selected usable frames, and cropped or arranged them in Canva. Lehtinen then used Codex to develop Python tools for aligning frames and correcting colours, scale, outlines, and weapon proportions. A coding agent could help repair generated artwork and fill some missing animation steps using existing material.

That repair process still needed visual review. Some corrections removed necessary parts of a character or distorted its legs. A consistent-looking processing rule could produce a visibly worse result. Sometimes the right decision was to undo it and keep an earlier version.

## What the player could see

Some of the most frustrating work involved relationships that were obvious in the game view. Fence sections needed to meet their posts correctly. A character needed to appear behind a raised object while remaining blocked by the part resting on the ground. A building's collision area needed to match its footprint, rather than its entire picture.

These details required repeated corrections. Characters appeared to stand on wooden forms, their legs disappeared at the wrong edge, and fence sections overlapped incorrectly. Lehtinen supplied annotated screenshots and assembled visual references in Canva to show the intended arrangement. A seemingly simple adjustment could still take several attempts.

Audio had a similar need for checking the actual result. Rönhovde described getting a swing sound working while the impact sound still failed to play as intended. Later work on the game's overall sound involved repeated listening and adjustment. Plausible code and assigned audio files were not sufficient evidence that the player would hear the right thing at the right moment.

## Checking both sides of co-op

The two-player mode showed how far a coding agent could help us go, and how much verification remained necessary. Codex helped develop the WebRTC networking layer, lobby flow, replicated entities, and tests. An impressive initial implementation was followed by fixes for death and revival, transitions, remote combat, and projectile behaviour. The [initial co-op commit](https://github.com/ItsComboz/TurkuAMK-LCNC-project/commit/a15c429) and [later combat fixes](https://github.com/ItsComboz/TurkuAMK-LCNC-project/commit/2b340ed) make that progression visible.

A connection being established did not tell us whether Player 2 had a good experience. Enemy movement could feel rougher on the second peer. Projectiles and impacts needed checking in both directions. Returning one player to the lobby introduced situations that ordinary two-player combat did not exercise. These problems emerged through playing and reporting specific failures, including cases where earlier work had already been described as finished.

AI also helped produce the tests and measurement tools used to investigate those failures. During the beta.2 review, testing included two separate native game processes, frame-time percentiles, and checks that forced TURN traffic actually used a relay in both directions. Active-play measurements on the test computer were close to 60 FPS at 1080p. Those results describe that workload and hardware; the local TURN tests do not establish reliability across every external provider or home network.

This was one of the more useful changes in how we worked: asking the agent to provide evidence that we could inspect, alongside its implementation. Reviewing frame times, received events, and the game view gave us firmer grounds for accepting a change.

## Learning to own the result

Our reflections are broadly positive about AI's usefulness, but they describe different kinds of value. Kasviaho benefited from explanations that supported learning. Laurila valued how quickly substantial functionality could be produced, while finding some generated code difficult to read and maintain. Virtanen's experience was positive overall, but he wanted to write and learn more of the code himself in future projects. These are compatible reactions to tools that can deliver an answer faster than a developer can fully understand it.

For our team, AI made many experiments practical and helped automate repetitive work. It also created work through incorrect assumptions, unnecessary rewrites, inconsistent artwork, and premature claims of completion. Clearer instructions helped, especially for code, but they could not replace playing the game, judging the artwork, and understanding how the systems interacted.

The most useful outputs were often ones we could keep checking and adjusting ourselves: a script with sensible Inspector settings, a repeatable asset-processing tool, or a test for a failure we had actually encountered. That is how we would judge the tools in another project: by the useful, understandable work that survives integration and testing, and by how much control we retain over the result.

---

### Basis for this viewpoint

This article was drafted with AI assistance for team review. It draws on our [AI-use logs](./AIUseLog/), the individual reflections by [Kasviaho](./AIUseExperience/Kasviaho.txt), [Laurila](./AIUseExperience/Laurila.txt), [Lehtinen](./AIUseExperience/Lehtinen.txt), [Rönhovde](./AIUseExperience/Rönhovde.txt), and [Virtanen](./AIUseExperience/Virtanen.txt), and the repository's commit history. Lehtinen's development conversation provides additional context. Commit authorship helps trace changes; it does not measure individual effort or establish how much of a change was generated by AI.
