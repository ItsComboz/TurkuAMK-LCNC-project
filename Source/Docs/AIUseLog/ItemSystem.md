# 02-11-2026

- Asked AI to generate an Item System that can be used to give player character different kinds of boosts.
    Output: System is not functionin as expected. Items can be picked up, but no stat changes or other things are being applied correctly.

- Aske AI to fix DMG increase not applying.
    Output: AI fixed this feature without a problem and now it works.

- Asked AI to fix projectile addition items not working at all.
    Output: AI fixed this feature without a problem and now it works.

- Asked AI to add item to deal fire DMG on hit to enemyes and to make sure it can be applied to enemyes and deal DMG
    Output: Fire DMG system that is functional and adjustable, but dosen't apply from projectile hits.

- Asked AI to fix projectiles not applying Burn effects.
    Output: Fire DMG now applies correctly.

- Asked AI to make items be able to have multiple effects, and not just one at a time.
    Output: Items can now have multiple different effects.

- Asked AI to fix projectile weapons completly over riding normal attacks, when those where expected as additional effects. 
    Output: Now Projectiles work as addition, and not over rides. Projectile cooldown dose not follow normal attacks Cooldown currently. 

- Asked AI to fix projectiles not following normal Attacks cooldowns.
    Output: Attacks are now synced with players normal attacks.

- Asked AI to add Max hp and Movement speed boosts as an option of a stat to change
    Output: It added these features, but they aren't functional without selecting what Stat to boost, even tho all of them have values set.

- Asked AI to change Stat boost to apply all the stats defined in the item and not just what is selected (1 of 3)
    Output: Stat Boost now applies all three configured bonuses at once: damage, movement speed, and max health. Max health pickups also restore the added health immediately.

- Asked AI to add more options to healing players with items. 
    Output: Can now heal max hp or no, and a heal on its own. 

- Asked AI to add PoisonDMG and let Fire stack with poison. But stop eather of these effects from stacking on top of itself.
    Output: AI added this features and it works as intended

- Asked AI to make fire/poison DMG stack on it self as adding dmg count. 1 count of Fire DMG deals 5 dmg, add 2nd fire item that add's 5 fire DMG. Now you would deal 10 fire DMG
    Output: AI added this feature and it works as inteded with Poison and Fire independently.

- Asked AI to add Lifesteal feature with 2 variables that can be changed and prefab to play particle when player gains HP from LifeSteal. Gaining more than 1 lifesteal item adds heal count together.
    Output: Lifesteal works as intended and dosen't let you over heal.


- Big promt for item pedestal creation: 
    We need a system for item pedestals. Item pedestal will be a prefab that spawns another item randomly from a pool of items. Pool of items should be a prefab list that is set in Unity Editor.

    "New Run" / "Run" = New game

    We are making a game where you play "Runs" and during one run you should only be able to see each item once regardless if you pick up the item or not. 

    When pools of items is out of items there should be item defined that the game defaults to. This item can be seen multiple times if need be. 

    We want 3 tiers of items that have theyr own rarity and adjustable drop rate in %'s.

    Common, Rare, Legendary. Each of these should have its own item pool.

    First roll for rarity of the item based of Drop rate %'s I mensioned earlyer, then choose a random item not already shown in the item pool. If no item is viable in that itempool, choose another item pool. If non have items that can be shown, spawn default item mensioned earlyer. 

    Itempools need to reset each time new run has been started. Moving to a new stage shouldn't reset the itempool, only new run. Items need to be rolled for and spawned when ItemPedestal is created. 

    Create prefab(s) and scripts as needed for this feature
        Output: Functional item pedestal scrip with adjustable item pool including drop rates etc. 

- Asked AI to fix few bugs regarding projectile shooting breaking after a while
    Output: Solution that fixed the problem permanently


- Big prompt for displaying a sign of what item dose next to it before picking it up: 
    I want to display a "sign" next to items when standing next to an item showing what the item dose and provides and its name to a player before its being picked up. 

    Create functionality that allows this to be displayed via prefabs later. Prioritise showing the sign above the item, if this would hide player prioritise it to be on the left side of the item, if it dosen't fit in camera screen fully on the left, put it on the right side. If possible make this feature take in to account 2 player character for multiplayer in the future. 

    You can set a big square as a prefab for it for time being. If possible the avoid hiding player feature mensioned should take to consideration the size of prefab used. This can be a adjustable square that we fit around the prefab later

    Create new Prefabs and Scirpts as needed

        Output: Item pickups show a reusable preview sign when a player enters the configurable preview radius. The sign displays the item name and configured effects, and tries positions above, left, then right while avoiding nearby players and staying within the camera view. Its footprint and proximity radius are adjustable on each pickup.

    
# 21-11-2026

Asked AI to change projectiles orientation when shooting so that projectiles visuals seem right.
    Output: AI changed projectile to be in correct orientation when shooting.

Asked AI to add particle effect when hitting enemyes or walls
    Output: There is now slot for Particle effects that playes when hitting enemyes or walls.

Asked AI to fix a bug where projectiles don't apply knockBack to enemyes.
    Output: Knockback is now applied as it was before and works correctly. 

Asked AI to give option to make projectiles AOE instead of single target.
    Output: Projectiles now do AOE effect and applies everything correctly.


# 22-11-2026

Asked AI to change projectile weapons to be a cone in front of player that can be adjusted how far apart they are if player gets more than 1 projectile weapon at once. 
    Output: Projectiles now evenly space out in front of the players attack direction with 15* degrees of separation, if there is more projectile weapons than fits in the 180* in front of the player game will start to condence them closer together to fit properly

Asked AI to change projectile weapons to use Player Current DMG for projectiles DMG output
    Output: Projectiles DMG now scales with players current DMG

Asked AI to change player movement speed stat to be negative in items for future tweaking/creating of items. Also adds movement speed lower limit so items can't take players to 0 or negative movement speed.
    Output: Item movement speed bonuses can now be negative. Player movement speed is clamped to an adjustable positive minimum of 0.1 by default, preventing the player from becoming unable to move or moving with a negative speed.


# 25-11-2026

Currently picking up a different type of projectile over rides the old projectile completly when intension was to add the new one. Asked AI to fix this feature.
    Output: ItemSystem now stores projectiles individually and uses them correctly.

# 26-11-2026

Asked AI to change player Bonus HP from items to be able to be 0 or negative.
    Output: Bonus HP can now be set to 0 or negative. Also AI changed Player Max HP function that it can't go below 0 to avoid edge cases. I didn't ask it to do it, but it understood to do it...?

Asked AI to also change Attack boost to be set to 0 if needed.
    Output: Attack DMG can now be set to 0 if needed.