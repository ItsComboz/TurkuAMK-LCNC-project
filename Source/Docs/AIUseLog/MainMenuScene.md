## 30-10-2026

### Starting main menu scene development

- Ask AI for advice on best practices of developing a main menu scene in Unity.

AI suggested:

````text
MainMenu (Scene)
├── Main Camera
├── Canvas
│   ├── Background (Image)
│   ├── Logo (Image)
│   └── Menu (Vertical Layout Group)
│       ├── PlayButton (Button)
│       ├── SettingsButton (Button)
│       └── QuitButton (Button)
└── EventSystem
````

- Ask AI to generate a Main Menu background over multiple prompt rounds.
![alt text](../Assets/UI/MainMenu/Background.jpg)

- Prompt Codex to integrate it into the main menu scene responsively and add animations desinged on animations desinged on chatGPT.

- Ask ChatGPT to generate a logo text image "Horsing Around" with goody yellow text with dark yellow borders.
![alt text](../Assets/UI/MainMenu/HorsingAroundLogo.png)

- Prompt codex to slide it in to a top center position with a smooth fade.

- Ask ChatGPT to generate a container blue "single player button" and a trash bucket red "two-player co-op" button.

![alt text](../Assets/UI/MainMenu/SinglePlayerButton.png)
![alt text](../Assets/UI/MainMenu/TwoPlayerCoopButton.png)

- Ask Codex to mint "single player" button click event to switch main  menu to merged stage 1 scene using scene manager.

- Use ChatGPT to find sounds.

- Use ChatGPT to generate "stage 1" image

![alt text](../Assets/Art/StageIntros/stage_1_text.png)

- Use Codex to add stage entry animation and sounds.

- Generate 3 buttons for co-op setup using ChatGPT

![alt text](../Assets/UI/MainMenu/P2PSetupAssets/Title.png)
![alt text](../Assets/UI/MainMenu/P2PSetupAssets/CreateOfferButton.png)
![alt text](../Assets/UI/MainMenu/P2PSetupAssets/AcceptOfferButton.png)

- Use ChatGPT to generate a plank style "return" button.

![alt text](../Assets/Art/return_button.png)

- Add co-op setup view with Codex.

- Use ChatGPT to generate a Quit button.

![alt text](../Assets/UI/QuitButton.png)

- Integrate the button returning to main menu from stages with Codex.

- Use ChatGPT generate a paper for P2P dialog.

![alt text](../Assets/UI/MainMenu/P2PSetupAssets/DialogPaper.png)

- Use Codex to integrate a construction site "larp" contract dialog for peer to peer signaling.


- Use ChatGPT to find paper sounds.

- Use Codex to integrate them to the p2p signaling dialog.