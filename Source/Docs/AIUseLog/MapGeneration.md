- Big start prompt for Map geneartion attempt 1:
    "Asset list = Folder in the project. 
    If this is a possible solution to use, do this. 

    I need an Map generation logic that takes a list of asset prefab tiles that it will generate next to each other to generate a map. I would like it to multiple categories of assets with different rules. Each category should take a list of assets. Center of the map, border areas of the map (North, East, South, West, North-East (Corner piece), South-East (Corner piece), South-West (Corner piece), North-West (Corner piece)), special tiles (These tiles are bigger than normal tiles (2x2) and are only generated limited number of times on the map. I want a variable that allows me to define how many times it can generate)

    Map should generate as even sided square shape with variable defines how many asset tiles each side is. For example, if I set this variable to 10 it generates map as 10x10, if I put 5 it generates it as 5x5. Border Area of map tiles should only generate on the edge of map in 1 layer on the Border area. 

    I need a variable that lets me define how far apart each tile will be. Map needs to generate when game starts. We want it to be randomised from the tiles we have set as prefabs for the script.

    I also want a way to generate Enemy units on the map automatically at random locations. And amount is based of Map size. I want a variable that allows me to define how many enemies should randomly spawn based of how many tiles have been generated. For example, I could set 2 enemies to spawn randomly for each 2 tiles generated. Both of these should be its own variable that can be changed in the editor. 5x5 area has 25 tiles. That would mean 24 enemies are spawned on the map. If area was 10x10 instead there would be 100 tiles and 100 enemies. 

    Random enemies spawned should take a list of Enemy assets that it takes and spawns randomly. Player character will be made to spawn at Middle of the play area. So 3x3 are of tiles in the center of map shouldn’t be able to spawn enemies."

        This prompt generated a "working" randomised map generation framework. It needs alitle bit of tweaking since its not randomly choosing all tiles from a list, but only choosing the asset set as number 1 on a list its supous to choose from.

- Asked AI to fix previously mensioned tile choosing mistake.
    Output was a few lines of change that fixed the functionality
    Currently settings need to be tweaked manually for different size of tiles, but it works when settings are correct


- Asked AI to: Take given source images and generate 128x128 pixel art images with litle added grass and other greenery, but keep it minimal only subtle details. Images have to be 128x128 pixels and PNG format. No transparent pixels, padding or empty borders. Make each Picture downloadable image that is ready to use for Unity 2D Project to be blaced side by side next to each other. Don't make each tile too similar.
    Output was what we asked from it. Tiles might need alitle bit of tweaking in the future, but it is a good start
Asked AI to: Take given source images and generate 128x128 pixel art images with litle added grass and other greenery, but keep it minimal only subtle details. Images have to be 128x128 pixels and PNG format. No transparent pixels, padding or empty borders. Make each Picture downloadable image that is ready to use for Unity 2D Project to be blaced side by side next to each other. Don't make each tile too similar.
    Output was what we asked from it. Tiles might need alitle bit of tweaking in the future, but it is a good start

Asked AI to change player spawnpoint location as a 3x3 area in the TOP left of the map, and create Boss area at bottom right of the map. 
    Output was a almoust functional, as locations where correct as asked, but I forgot to ask for a Prefab box for those objects.

Asked AI to add Prefab slot for those areas to fix issue above. 
    Output was functional and added the needed prefab slots correctly.

Asked AI to remove now unnesessary prefab slots for "North West Corner tiles" and "South East Corner tiles" and generation for them.
    Output: I wrote "South West corner tiles" by acsident, and AI understood to confirm if I ment South East Corner tiles. Which is very impressive understanding. AI removed those now unneeded features flawlesly

# 08-11-2026

- Ask Codex to add grass to the green background.


## 09-11-2026

Asked AI to generate 2D Assets to keep building assets for Map generation.

## 10-11-2026

Asked AI to remove previously added Map Border feature, as it wasn't what we wanted.
    Output: AI removed sayd feature and old border system still works that I actually want to use

Asked AI to move boss spawn area to South Easy corner since it was in the midle east wall for some reason
    Output: AI moved reserved area to be the bottom right corner as instructed

Asked AI to let player spawnlocation to be adjustable relative to Player Spawn area prefabs.
    Output: Player Spawns now at an adjustable position, but adjustement seems to be bit wonky so fine tooning can be bit iffy...

# 08-11-2026

Asked AI to generate more Assets for Player Spawn area. 

Asked AI to generate chain link fences for walls of the playable area
    Output: Spent an hour to get the kind of assets I wanted.....


# 16-11-2026
Asked AI to fix issue with Special rooms generating on top of Border tiles. 
    Output: Now Special item rooms won't break map borders


