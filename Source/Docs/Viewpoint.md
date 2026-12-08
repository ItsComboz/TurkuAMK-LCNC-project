# Viewpoint: Using AI in Game Development

During a two-month Low-Code/No-Code course at Turku University of Applied Sciences, we developed Horsing Around, a game in which wild horses armed with sledgehammers fight construction workers. Throughout the project, we made extensive use of ChatGPT, Codex, and GitHub Copilot, from initial ideation to the release of the game.

The project highlighted both AI's ability to solve complex problems and its astonishing inability to perform seemingly simple tasks. While programming an entire multiplayer system proved relatively straightforward, getting a walking character to alternate its footsteps could turn out to be nearly impossible.

## From Idea to Implementation

Image generation is an excellent tool for exploring ideas. In fact, our entire game originated from an absurd AI-generated image that became the starting point for our game's concept.

Creating concepts for different characters, environments, objects, and user interface elements was quick. We could experiment with various visual styles and ideas without having to draw every alternative by hand. This significantly lowered the barrier to exploring ideas that we might otherwise have lacked the time or skills to pursue.

However, problems began to emerge when we no longer wanted AI to come up with something new, but instead wanted it to implement exactly what we had envisioned.

## When Creativity Becomes a Problem

Generating a visually impressive image and producing usable game assets are two very different tasks.

A game character needs to look consistent regardless of the direction it is facing, walking, or attacking. Its clothing, proportions, colours, and equipment must remain consistent from one animation frame to the next.

Image generation models were surprisingly terrible at this.

For example, our game's first boss, Slab Mihail, wields a hammer made of concrete and rebar. When generating animations, the length of the hammer's handle would vary, the concrete head would change shape, and the rebars would point in seemingly random directions.

Another example was how a character's head or legs could grow and shrink between animation frames, making the character appear to pulsate.

Attack animations proved particularly difficult. For instance, when a character has its back to the camera and strikes forward, the hammer should naturally be partially or completely obscured by the character's body. Instead, the image generation model repeatedly drew the hammer behind the character's back, making the entire attack motion nonsensical.

Providing more precise instructions did not always help either. AI could accurately explain in words what the animation should look like, yet still generate an image containing exactly the same mistakes.

Ultimately, the most effective approach was often to generate a large number of images and select the usable animation frames from among them. Sometimes, the desired result was achieved more by chance than through effective prompting.

## AI Fixing Its Own Mistakes

Interestingly, where image generation models struggled to maintain visual consistency, the coding agent Codex proved considerably more capable.

We used it to develop Python tools that could programmatically standardise proportions, colour palettes, outlines, and character positioning across animation frames. Codex was also able to use existing animation frames as references and independently generate missing intermediate frames using an image generation model.

Naturally, not all automated corrections were successful. Sometimes, image processing removed essential parts of a character or distorted its proportions even further.

The advantage of this approach, however, was that once a tool worked correctly, it could process multiple inconsistent images without requiring each one to be corrected individually.

When working with AI, it is therefore sometimes worth considering whether asking it to build a tool for performing a task makes more sense than repeatedly asking it to perform the same task.

## Programming Was AI's Strongest Area

Our experiences with AI in programming were generally much more positive. Initial implementations of player movement, enemy attacks, procedural map generation, and various gameplay mechanics could be produced quickly.

AI was also useful for learning programming. It could explain how code worked, interpret error messages, and provide step-by-step instructions for using Unity.

Coding agents such as Codex and GitHub Copilot proved particularly effective because they could explore the existing project and make changes directly to its source code.

With their help, we could implement substantial systems in a relatively short amount of time, whereas programming them manually would have taken considerably longer.

One of the most impressive examples was our game's WebRTC-based two-player co-op mode. With the help of Codex, we implemented a custom networking layer responsible for synchronising players, enemies, projectiles, animations, and gameplay events between two computers.

Although the implementation later required several fixes and refinements, the scope and functionality of the initial implementation were impressive.

## New Features, Old Problems

The efficiency of coding agents also had a downside. Introducing a new feature could inadvertently break something that had previously worked.

For example, player movement had to be fixed several times as a result of changes made while developing other features. AI would also occasionally rewrite an entire script when the desired change would only have required modifying a few lines of code.

In a group project, another challenge was that AI was naturally unaware of how responsibilities had been divided within the team or what other team members were working on. It could suggest, implement, or modify functionality that fell within another team member's area of responsibility, potentially interfering with their work.

AI-generated code was not always particularly readable either. Quickly implementing a working feature is valuable, but if no one understands how it works later on, the initial time savings can ultimately become a disadvantage.

## The Difficulty of Spatial Reasoning

AI's poor spatial reasoning became apparent beyond image generation as well.

Positioning fences, buildings, and other objects on the construction site, along with defining their collision boundaries and rendering order, sometimes proved surprisingly laborious.

To a human, it is fairly obvious that a character should be able to walk behind a tall object and be visually obscured by it, without being able to walk through the object itself.

To AI, this was not quite so obvious...

Correcting such issues could require numerous attempts. Despite screenshots, detailed written instructions, and even manually created visual examples, the results did not always match what we wanted.

It was peculiar to see how the same coding agent that could implement a complex networking protocol could struggle for a considerable amount of time to correctly connect two sections of a fence.

## Optimisation and Testing

One of the most useful applications of AI was investigating and optimising the game's performance.

The two-player mode in particular initially suffered from performance issues. With the help of Codex, we were able to analyse performance, identify bottlenecks, and implement optimisations accordingly. On our test computer, active gameplay reached close to 60 frames per second at Full HD resolution.

We also used AI to build automated regression tests to verify that new changes did not break previously established behaviour. This made AI-assisted development more controlled and reliable.

The importance of manual testing and verification also became increasingly apparent throughout the project, as AI would occasionally declare a task complete even though the implementation did not actually meet the requirements.

## What About Learning?

AI enabled us to implement features that might otherwise have been beyond our existing skills or the time available to us.

At the same time, this raises the question of how much we actually learn when working with AI.

If you ask AI for a complete implementation without taking the time to understand it, you can end up with a complex piece of software without knowing how it works. On the other hand, AI can serve as an excellent personal tutor, explaining concepts, answering questions, and helping you understand mistakes.

Much therefore depends on whether AI is used to develop one's own skills or to substitute for them. Both perspectives emerged within our group, and some of us developed a desire to learn to write more of our own code in the future.

## Final Thoughts

AI enabled us to achieve a considerably more ambitious result than would otherwise have been possible within two months.

At its best, it dramatically accelerated development, solved complex technical problems, and automated laborious tasks. At its worst, correcting a simple issue took dozens of attempts, and the result could end up being worse than the starting point.

When developing a locally played game, where much of the functionality can be verified visually and through gameplay, AI can take on a substantial role. However, in production systems serving external users, where security, privacy, and operational reliability are particularly important, the degree of responsibility delegated to AI must be considered much more carefully. A seemingly functional result does not necessarily mean that the system is secure or reliable.

Based on our experience, using AI effectively is not simply about writing good prompts. It is also about recognising when to give AI creative freedom, when to impose strict constraints, and when to approach the problem in an entirely different way.

AI can write code, generate graphics, and build complex systems, but the responsibility for ensuring that the result works and lives up to the original vision ultimately remains with the developer.