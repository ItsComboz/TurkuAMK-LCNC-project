# Local Unity editor tools

Keep local editor startup configuration and future validation scripts in this ignored folder. Unity excludes Editor-folder scripts from player builds.

- `MainMenuPlayModeStartup.cs` selects the Editor Play Mode start scene. Use `GameFlow.MainMenuScenePath` for the menu or `GameFlow.FirstStageScenePath` for Stage1.
- Menu, stage presentation and P2P validation keep their existing Tools menu entries and `-executeMethod` class names.
- This folder and `Assets/Editor.meta` are local and untracked.
