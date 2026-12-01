- Asked AI to generate "Simple player controller"
  - Outcome was "Functional" but needed litle bit of tweaking to work as intended. Mainly had to make the script easyly adjustable

- Asked AI to generate: "I have a moving player character in 2D, I want camera to follow the player with a slight delay. How?"
  Resultedly came out a funcitonal camera follow script that's follow speed can be adjusted

- Asked AI to: "I need Local client camera's Target function to be set as Local clients players character when game starts. This is for multiplayer so it needs to work with local camera to local player"
  AI implemented a solution that sets the camera's target to the local player's character when the game starts. AI implemented the whole feature by itself and it is functional. Yet to be seen if it will work with multiplayer as intended, but the implementation is solid and should work with minor adjustments if needed.

- Asked AI how to implement a distance cap of how far a camera can be from player
  Output was functional addition to scipt that was automaticly added to a script. This output can be adjusted manually from Unity inspector

- Asked AI to generate simple directional attack script
  AI's output was funcional, but needs added features. It already includes prefab slot for attack box that checks if something hits. It dosen't include Attackspeed function currently.

- Asked AI to add features: Attackspeed, Detect and damage enemy in HitBox, Attack button hold down
  Functionalities where automaticly implemented, and function as wanted. These functions variable's can be changed in Unity Editor.

| Päivä          | Tekijä    | Tehtävä                | AI-työkalu           | Mitä pyydettiin?                                                                       | Mitä AI tuotti?                        | Mitä käytettiin?                            | Tarkistus / muokkaus                                                                                     | Havainto                                                                                               |
| -------------- | --------- | ---------------------- | -------------------- | -------------------------------------------------------------------------------------- | -------------------------------------- | ------------------------------------------- | -------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------ |
| 23.10.2026     | Sebastian | Hevoshahmon animaatiot | ChatGPT              | 128×128 px sprite sheet, nelisuuntainen kävely ja idle-animaatiot                      | 512×512 px hahmoarkki                  | Visuaalinen lähtökohta ja sprite sheet      | Kuvan tausta/tiedostomuoto piti tarkistaa; animaatiot pilkottiin ja asetettiin Unityyn itse              | AI nopeutti ideointia, mutta valmis tulos ei ollut automaattisesti Unity-valmis                        |
| 23.–26.10.2026 | Sebastian | Unity Animator         | Perplexity / ChatGPT | Ohjeet sprite sheetin slicaukseen, animaatioklippien luontiin ja Animatorin asetuksiin | Vaiheittaiset ohjeet ja C#-esimerkkejä | Ohjeiden pohjalta tehty Animator Controller | Virheellisiä transitioneita korjattiin ja asetukset testattiin Unityssä                                  | AI osaa selittää perusvaiheet, mutta käyttöliittymän erot ja projektin virheet vaativat omaa testausta |
| 26.10.2026     | Sebastian | Pelaajan liike         | ChatGPT / Perplexity | Unity 6 -yhteensopiva liikeskripti Input Systemille                                    | HorseMovement.cs-skripti               | Skriptin rakenne ja Input System -tuki      | Alkuperäinen legacy-input-ratkaisu ei toiminut projektin asetuksilla; korvattiin Input System -versiolla | AI-ratkaisu pitää sovittaa projektin asetuksiin, eikä ensimmäinen vastaus aina toimi                   |

# 01-11-2026

- Use ChatGPT to find horse death sound effect.

- Integrate death sound and animations using Codex.

# 02-11-2026

Asked AI to fix player attack check prefab being placed incorrectly from incorrect player location.
Output: Feature was fixed and now works properly in all 4 directions of attack

# 29-11-2026

- Generate new default frames for player via usual process.

# 30-11-2026

- Generate player death animation frames via usual process.

- Find and add hit audio (AI-Assisted)

- Generate player walk frames via usual process.

