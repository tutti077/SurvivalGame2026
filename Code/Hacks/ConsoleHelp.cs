using Sandbox;

namespace Survival;

/// <summary>
/// <c>help [filter]</c> (alias <c>commands</c>): prints every console command this project adds, with its
/// arguments, what it does and an example. The table is maintained by hand — add a row whenever you add a
/// <c>[ConCmd]</c> (CLAUDE.md rule) — because the engine's reflection over ConCmd methods is not reachable
/// from game code and a hand-written line can carry an example, which a signature cannot.
/// </summary>
public static class ConsoleHelp
{
	readonly record struct Row( string Group, string Command, string Args, string What, string Example );

	static readonly Row[] Rows =
	[
		// ---- wind / grass / sky
		new( "World", "windtest", "[1-5]", "Hold a forced gust blowing toward the camera's right (face north, it blows east); 1 breeze … 5 hurricane (the max). Plain windtest switches it off.", "windtest 3" ),
		new( "World", "underground_info", "[reload]", "The underground (data/underground.json): the layers and their pickaxe tiers, the loot rooms of the 64 m chunk under the camera (and whether a room's chest was broken in this world), how deep its voxel column reaches and how many room chests stand; reload re-reads the JSON.", "underground_info" ),
		new( "World", "pipe_info", "[radius m|reload]", "Pipe systems (data/pipe_systems.json): the systems in the cells round the camera, nearest first - where each meets the ground, where its crushed tip and its cement cube are buried, and a terrain_cam line; reload re-reads the JSON. world_find pipe [radius] park flies to the nearest.", "pipe_info 6000" ),
		new( "World", "weather", "[id|auto|reload]", "The weather (data/weather.json: clear, breezy, overcast, thunderstorm): no argument lists the states, an id makes the host switch now (a thunderstorm = wind 1.0 under the storm sky: the sea's biggest swell), auto flips the automatic cycle, reload re-reads the JSON.", "weather thunderstorm" ),
		new( "World", "world_save", "", "Host: write the whole world save now (time of day, weather, wind, felled trees, mined rocks, picked bushes, bases, vehicles, storage, ground piles, corpse bags, crops, voxel digs, pod serials, every player's position and bed claim, every player's character) AND a manual save file - what the pause menu's Save button does. WorldSaves/<world>/world.sav + saves/<save>-manual-<YYYYMMDD-HHMMSS-mmm>.sav (packed + checksummed).", "world_save" ),
		new( "World", "world_autosave", "", "Host: write an autosave now - what the timer and the quit buttons do: saves/<save>-<#>-<YYYYMMDD-HHMMSS-mmm>.sav, # cycling 1 to the world's autosaves kept, the oldest autosave past that count deleted (manual saves never are).", "world_autosave" ),
		new( "World", "world_saves", "[world]", "Lists a world's save files newest first with the menu's labels (Autosave 3 - Dec 7, 2:14 PM / Manual save - ...), their file names and row numbers, and its autosave settings - the loaded world when no name is given.", "world_saves" ),
		new( "World", "world_save_settings", "[minutes] [kept] [world]", "Prints or sets a world's autosave interval (real minutes, 0 = only on quit) and how many autosaves it keeps (1-30) in its world.json - the main menu Load page's Autosave every / Autosaves kept. The loaded world when no name is given; extra old autosaves go at the next autosave.", "world_save_settings 1 3" ),
		new( "World", "world_load", "<world> [continue|latest|row|file]", "Host / offline: what the main menu's Load button does - leaves the current world (an autosave) and loads <world> from its live save (continue, the default) or from one save file (latest, a world_saves row number or a file name), which becomes the live save first.", "world_load MyWorld latest" ),
		new( "World", "test_character", "[0|1]", "Prints or sets the test character switch (data/test_character.json, kept on this machine). On, every player-scoped save (character, quests, recipes, hints, controls, map markup) goes to players/test_<key>/ instead of the real players/<key>/, so test play never touches the real character; the build label adds \"test character\". Can be turned on any time; turning off is refused inside a running world. Tools/run_tests.py turns it on.", "test_character 1" ),
		new( "World", "world_players", "", "main.scene: the host lists every player of the world (Steam key, pod or saved-spot arrival, pawn owner, where it stands, last saved spot); a joined client prints its join (host world received, voxel strokes / scatter rows caught up, world ready, own pawn).", "world_players" ),
		new( "World", "world_save_export", "[world] [save file]", "Writes every part of a world's packed save (world.sav) as readable JSON to WorldSaves/<world>/save_export/ - the loaded world when no name is given; with a save file (file name, latest or a world_saves row) that file's parts go to save_export/<file>/.", "world_save_export MyWorld latest" ),
		new( "World", "atmosphere", "[reload]", "The air of the biome the camera stands in (data/biome_atmosphere.json: mist + shade per biome, on top of the distance fog): no argument prints the live mix, reload re-reads the file.", "atmosphere reload" ),
		new( "World", "wind_base", "[0-1]", "Host: the steady wind (0 calm, 0.25 default, 1 storm) in a scene WITHOUT a WeatherSystem; with one the weather owns the wind (use weather). No argument prints it.", "wind_base 1" ),
		new( "World", "wind_toggle", "", "Scene wind on / off live (trees + grass stand still when off).", "wind_toggle" ),
		new( "World", "groundcover_toggle", "", "Clover ground cover flowers (white clover, speedwell, buttercup, self-heal) on / off live.", "groundcover_toggle" ),
		new( "World", "net_cull", "[0|1]", "Creature network range cull (host): a scav or animal is sent to a client only while that client's pawn is within its stay range + 50 m (tames always). No arg toggles; 0 = everyone gets every creature, for an A/B.", "net_cull 0" ),
		new( "World", "grass_toggle", "", "World grass on / off live (applies as chunks refresh) — the quickest fps bisect.", "grass_toggle" ),
		new( "World", "grass_push", "[0|1|reload]", "Grass bends away from players and creatures walking through it (data/grass_push.json, grass_blade.shader). No arg toggles; reload re-reads the JSON.", "grass_push 0" ),
		new( "World", "water_steps", "[0|1]", "Water footsteps (wading and swim strokes), off since 2026-12-28 at Mark's ask. No arg toggles.", "water_steps 1" ),
		new( "World", "cycle_toggle", "", "Day / night cycle group on / off (terrainTest ships it ON since 2026-10-21: cycle + sky dome + disks + moon).", "cycle_toggle" ),
		new( "World", "cycle_day", "", "Jump the cycle to noon.", "cycle_day" ),
		new( "World", "cycle_pause", "", "Freeze / resume the day-night cycle where it is (sun and sky stay lit).", "cycle_pause" ),
		new( "World", "cycle_night", "", "Jump the cycle to midnight.", "cycle_night" ),
		new( "World", "look_v2", "[0|1]", "Look v2 (2026-12-26): sky light shaped by the surface direction, sun through backlit leaves, AgX tonemap, light sharpen. No arg toggles; 0 = the look before, for an A/B. Tune on the Day Night Cycle's Look v2 group.", "look_v2 0" ),
		new( "World", "look_face", "[0|1]", "Look v2 face light (2026-12-28): near ground lit per face and the sun gathered on faces square to it (no extra shine). No arg toggles; needs look_v2 on. Knobs: Sun angle floor / power on the Day Night Cycle.", "look_face 0" ),
		new( "World", "bed_use", "", "The local pawn uses the nearest standing bed as if E were pressed on it (claims it if it can, lies down; the host refuses past the bed's use reach), or gets up when it is in bed. Works on a client too.", "bed_use" ),
		new( "World", "party_raid_status", "[reload]", "Host: every player's party raid rules (data/party_raids.json) one line each, ok / NO - world age, days since their last party raid, last death, weapon in bag / hotbar, metres from their bed (no bed: pod landing / spawn), seconds since their last attack started - and whether a pack is on them now. reload re-reads the JSON first.", "party_raid_status" ),
		new( "World", "party_raid_now", "[name]", "Host: a feral pack (packSize from data/party_raids.json) spawns behind your pawn now - or behind the first player whose pawn name holds <name> - and hunts it, whatever the rules say. A forced raid does not count as that player's raid of the day.", "party_raid_now" ),
		new( "World", "bed_info", "", "Every pawn's bed state (claimed bed, in bed, seconds lain, asleep) and the day clock's sleep state (fast-forward, hour, day).", "bed_info" ),
		new( "World", "pawn_toggle", "", "terrainTest: the same as L — fly camera → playable pawn, pawn → fly camera.", "pawn_toggle" ),
		new( "World", "nameplates_reload", "", "Re-read data/nameplates.json (overhead nameplate sizes, scale curve, fades, targeting range).", "nameplates_reload" ),
		new( "UI", "ui_theme", "[id|reload]", "UI theme from data/ui_themes.json: no argument lists them, an id switches (saved per machine; menus restyle on their next build, the main menu live), reload re-reads the JSON.", "ui_theme frost" ),
		new( "UI", "hints", "[0|1]", "First-time hint cards on / off for you (saved per player in hints.json; Settings > Game settings > Show hints). No argument prints the state and the cards you have seen.", "hints 0" ),
		new( "UI", "hints_reset", "", "Forget which hint cards you have seen, so each shows once more: a tool card the next time that tool is out, the getting-started tips after a pod exit. Settings > Game settings > Show all hints again.", "hints_reset" ),
		new( "UI", "hints_show", "<grapple|melee|bow|build|start>", "Show that hint card now (start = the five getting-started tips in order) without touching the seen flags.", "hints_show build" ),
		new( "Hacks", "unstuck", "", "Any player: put your own player back at your bed / spawn, once per world load (also Settings > Dev tools > Unstuck).", "unstuck" ),

		// ---- hacks
		new( "Hacks", "hacks", "", "Print every hack flag and its value.", "hacks" ),
		new( "Hacks", "tuning_reload", "[file]", "Re-read one data JSON through its catalog (tuning_reload animal_behaviors), or every data file with no argument. The tuning editor (python Tools/tuning_editor/server.py, a localhost page) triggers this by itself within 2 s of a save.", "tuning_reload animal_behaviors" ),
		new( "Hacks", "give", "<resourceId> [amount]", "Host puts an item straight into your hotbar / inventory.", "give resource_woodBasic 20" ),
		new( "Hacks", "equip", "<resourceId>", "Give one of the item into hotbar slot 1, select and equip it.", "equip club_wood" ),
		new( "Hacks", "hoe_mode", "<till|grass|bare|grade>", "Set the equipped hoe's ground mode without opening its menu (Attack2 in play).", "hoe_mode grade" ),
		new( "Hacks", "hoe_menu", "", "Open / close the equipped hoe's mode menu (dev screenshots; Attack2 does it in play).", "hoe_menu" ),
		new( "Hacks", "cultivator_menu", "", "Open / close the equipped cultivator's seed menu (dev screenshots; Attack2 does it in play).", "cultivator_menu" ),
		new( "Hacks", "cultivator_seed", "<seed id> [yaw]", "Pick the equipped cultivator's seed (and the plant yaw in degrees) without its menu.", "cultivator_seed seed_radish 90" ),
		new( "Hacks", "combat_feel", "[0|1]", "Host only, applies to everyone: every combat feel part at once (hit stop, feral tell, hit effects, camera kick, swing weight, swing tail, block bounce, windup tell, punch tell); each keeps its own switch underneath. No value toggles; every combat_* command prints all the switches. All on by default.", "combat_feel 0" ),
		new( "Hacks", "combat_hitstop", "[0|1]", "Host, everyone: attacker and victim freeze for a few frames on a clean hit (0.07 s, a heavy 0.11 s; presentation only, the host's timings do not move).", "combat_hitstop 0" ),
		new( "Hacks", "combat_tell", "[0|1]", "Host, everyone: a feral plants its feet and its blade glints amber for 0.25 s before it lets a charged swing go (it never runs into a heavy because of it).", "combat_tell 0" ),
		new( "Hacks", "combat_hitfx", "[0|1]", "Host, everyone: blood (flesh) or sparks (robots, props) where a blade lands, a deeper layer under the hit sound, and a hit feral flinches.", "combat_hitfx 0" ),
		new( "Hacks", "combat_kick", "[0|1]", "Host, everyone: the camera kicks a little when you land a hit and more when you take one (heavies harder).", "combat_kick 0" ),
		new( "Hacks", "combat_swingweight", "[0|1]", "Host, everyone: your camera sways along your own swing as it is let go, and a heavy's swoosh is deeper and louder.", "combat_swingweight 0" ),
		new( "Hacks", "combat_tail", "[0|1]", "Host, everyone: the blade slows as it nears the end of its swing path, right after the damage sweep (animation only; the hit path and timings are unchanged).", "combat_tail 0" ),
		new( "Hacks", "combat_windup", "[0|1]", "Host, everyone: every drawn windup (a player's light, a held heavy's further pull, a feral's) covers 80% of the way back in the first 20% of its time, then creeps the rest slowly until it strikes, so the coming attack reads (the windup's length is unchanged).", "combat_windup 0" ),
		new( "Hacks", "combat_punch", "[0|1]", "Host, everyone: the F punch moves only the left arm on the player model - pulled back over the punch windup less 0.1 s, then thrown so the fist lands with the hit; off, the whole upper body plays the fist set's left hook.", "combat_punch 0" ),
		new( "Hacks", "combat_bounce", "[0|1]", "Host, everyone: a blocked or chambered swing bounces back off the guard instead of stopping there.", "combat_bounce 0" ),
		new( "Hacks", "swing_path_watch", "[0|1]", "Host only, applies to everyone: log each swing's damage sweep and the visible weapon tip frame by frame in the pawn's level frame ([SwingPath]: height above the feet against azimuth, the aim pitch, their gap).", "swing_path_watch 1" ),
		new( "Hacks", "swing_dir", "L|R|U", "Set the attack the next swing uses (Left, Right or the overhead) as mouse movement would; the sword rests on that side.", "swing_dir U" ),
		new( "Hacks", "wingsuit_level", "[1-5]", "Everyone's wingsuit (host only) from the next deploy: 1 drag suit (no steering, keeps momentum then tapers to a slow fall), 2 light wingsuit (glides, sinks faster), 3 wingsuit, 4 powered wingsuit (Shift thrust, 1 fuel per 5 s); every suit stops climbing at 600 m; 5 hoverboard is console only (stand on it: W/S drive, A/D turn, Shift up, Ctrl down). Settings > Dev tools (1-4). No argument prints it.", "wingsuit_level 4" ),
		new( "Hacks", "acro_test", "", "Your pawn runs the Acrobatic Shot augment (backflip up to 1.5x the jump height, a full-draw arrow along the aim 0.2 s in, the hero landing) without installing it or its cooldown. Needs the ground, a bow out and an arrow in the bag. For filming the clips.", "acro_test" ),
		new( "Hacks", "wingsuit_test", "[meters]", "Lift your pawn this high (default 80 m) and open the wingsuit through the normal deploy path - no wingsuit gear or mid-air jump needed.", "wingsuit_test 120" ),
		new( "Hacks", "playtest_mode", "[on|off]", "Host: playtest mode for everyone (Settings > Dev tools > Playtest mode, saved): stamina drains, the map is covered until explored, menus list only learnt recipes, build pieces cost their materials and the carry weight limit is on. Off puts your dev switches back. No argument prints it.", "playtest_mode on" ),
		new( "Hacks", "stamina_infinite", "[0|1]", "Host: infinite stamina for every player on / off (Settings > Dev tools > Stamina drain does the same; on by default). No argument prints it.", "stamina_infinite 0" ),
		new( "Hacks", "scav_difficulty", "[1-7]", "Host: scav difficulty level, 1 the real scav (dumbest) .. 4 Medium .. 7 God (fights like a player); Settings > Dev tools > Scav difficulty. No argument prints it.", "scav_difficulty 4" ),
		new( "Hacks", "scav_styles_reload", "", "Host: re-read Assets/data/scav_combat_styles.json (the scav difficulty ladder) without restarting.", "scav_styles_reload" ),
		new( "Hacks", "scav_brawl", "[champLevel] [mobLevel] [mobCount] [rounds]", "Host: scav-vs-scav brawl 10 m in front of you - one scav at champLevel against mobCount at mobLevel (default 5 vs 5 x 1), rounds one after another, [Brawl] RESULT tally.", "scav_brawl 5 1 5 3" ),
		new( "Hacks", "scav_brawl_stop", "", "Host: end a running scav_brawl and remove its fighters.", "scav_brawl_stop" ),
		new( "Hacks", "combat_volumes", "[damage|block|hitbox|all] [0|1]", "Combat debug volumes for everyone (host only; Settings > Dev tools): damage = each frame's blade sweep capsules + pivot ray (red host, orange a client's replay) and the host's hit markers; block = the front-arc body shell (green up, yellow rising) + the guard bar's catch capsule (cyan) and block markers; hitbox = every solid collider on each combat pawn. No value toggles; no argument prints them.", "combat_volumes all 1" ),
		new( "Hacks", "net_resync", "", "Ask the host to send every networked object's full state to all clients again (Settings > Dev tools > Resync players); for a desync after a code hotload.", "net_resync" ),
		new( "Hacks", "bodies_clear", "", "Anyone (the host does it): remove every killed body now - ferals and robots lying limp, animals in their death pose (Settings > Dev tools > Clear dead bodies). They also go by themselves 60 s after the kill, and past 12 bodies the oldest goes first.", "bodies_clear" ),
		new( "Hacks", "bodies", "", "Host: how many killed bodies lie in the world now (each goes 60 s after the kill, at most 12 at once).", "bodies" ),
		new( "Hacks", "player_list", "", "Every player pawn with its number, position (m) and health - the numbers the other player_ commands take (Settings > Dev tools > Players is the same list).", "player_list" ),
		new( "Hacks", "player_bring", "<number|name>", "Host: teleport that player to just in front of you (Dev tools > Bring them to me).", "player_bring Rumple" ),
		new( "Hacks", "player_goto", "<number|name>", "Host: teleport yourself next to that player (Dev tools > Bring me to them).", "player_goto 2" ),
		new( "Hacks", "player_respawn", "[number|name]", "Host: send that player back to their bed / spawn with full pools - not a death, no loot bag. No argument respawns you.", "player_respawn 2" ),
		new( "Hacks", "god", "[0|1]", "Host: godmode for your own player - no health loss from anything (hits, falls, hazards, status ticks); stamina is stamina_infinite. No argument flips it. Not saved: off again next session.", "god" ),
		new( "Hacks", "player_god", "<number|name|all> [0|1]", "Host: godmode for that player (a number or name from player_list, which marks them 'god'), or for everyone with all. No value flips it.", "player_god all 1" ),
		new( "Hacks", "slowmo", "[0|1|speed]", "Host: slow motion for everyone - the whole scene at 0.2x (or the speed you give, 0.05-1) to study swings (Settings > Dev tools > Slow motion). No argument flips it. Not saved.", "slowmo 0.1" ),
		new( "Hacks", "carry_weight", "[0|1]", "Host: the carry weight limit for every player on / off (Settings > Dev tools > Carry weight limit; off by default). On: over the max carry weight (100) a player is overweight - no loot magnet, half speed, no sprint / jump / grapple, 3 stamina/s while moving, stuck at an empty bar. No argument prints it.", "carry_weight 1" ),
		new( "Hacks", "health_infinite", "[0|1]", "Host: infinite health for every player on (1) or off (0); no argument flips it (Settings > Dev tools > Infinite health, under Stamina drain; off by default). Nobody loses health from anything, heals still land. Saved like every dev setting; combat_test needs it off.", "health_infinite 1" ),
		new( "Hacks", "fall_damage", "[0|1]", "Host: fall damage for every player off (0) or on (1); no argument flips it (Settings > Dev tools > Fall damage; on by default). Saved like every dev setting.", "fall_damage 0" ),
		new( "Hacks", "day_lock", "[0|1]", "Host: jump the clock to noon and hold it there on every peer (Settings > Dev tools > Lock daytime). No argument prints it.", "day_lock 1" ),
		new( "Hacks", "character_creator", "[0|1]", "Host: players with no saved character get Settings > Character on their first join (Settings > Dev tools). Off while testing, on for playtests. No argument prints it.", "character_creator 1" ),
		new( "Player", "player_action", "[clip] [seconds]", "Plays one of the player body's action clips on your pawn so you can look at it in play (every peer sees it): drop_item, harvest_low (bends over; standing still), harvest_mid, harvest_high, use_reach, craft_loop, eat, drink, weapon_stow, weapon_draw, pickaxe_slam, hoe_chop, cultivator_plant, feed, emote_wave, emote_point, emote_thumbs_up, emote_cheer, emote_dance (whole-body ones only while standing still). Seconds stretches eat (more chewing) and the loops. No argument lists them.", "player_action eat 3" ),
		new( "Player", "player_motion", "[0|1|reload]", "The player body's live lean into speed-ups, stops and turns, landing tip and grapple-rope hang (data/player_motion.json, tuning editor tab Player): 0 off and 1 on on this machine to compare, reload re-reads the file; no argument prints the numbers.", "player_motion 0" ),
		new( "Player", "character_edit", "", "Open Settings > Character: your name (floats over your head for others), body, skin tone, hair style, hair colour and stasis suit colour.", "character_edit" ),
		new( "Player", "character_look", "[body 0|1] [skin 0-9] [hair id] [hair colour 0-9]", "Sets your character's look and saves it (body 0 male / 1 female, skin tone 0 Nordic fair ... 9 Deep brown, hair style id like short_crop, braid or bald, hair colour 0 Platinum blond ... 9 Grey; a hair style the body does not have falls back to that body's default). No argument prints the lists.", "character_look 1 7 braid 4" ),
		new( "Player", "character_reset", "", "Delete your saved character.json, so the next join asks again when character_creator is on.", "character_reset" ),
		new( "Player", "character_list", "", "Lists this account's characters on this machine (main menu Characters page): name, id (original = the Steam id's own folder), save key, last world, and any \"this world only\" lock, left-world flag or fresh state; * marks the one picked for the next world.", "character_list" ),
		new( "Player", "character_select", "[id|original]", "Main menu only: picks the character the next world loads (its own folder players/<steamid>-<id>/; original = players/<steamid>/). Refused inside a running world.", "character_select original" ),
		new( "Player", "character_unlock", "", "Main menu only: the back door for a broken \"this world only\" save - frees the picked character from its world lock (character.json) and flags it as having left that world; it can then start or join any world, and coming back to that world is announced to everyone there (and locks it again). character_list shows locks and left flags.", "character_unlock" ),
		new( "Player", "character_info", "", "Print every player pawn's synced character: name, body, skin tone, hair style, hair colour, engine head (first-person arms) and suit colour.", "character_info" ),
		new( "Player", "character_save", "", "main.scene: the host writes every player's character now (bag, hotbar, worn gear, augments, health, stamina, food, status effects) to players/<steamid>/character_state.json and prints what each holds; a joined client writes its own copy of the character it has on this server.", "character_save" ),
		new( "Player", "client_saves", "", "Host machine: lists the joiners' characters it keeps (players/<key>/host_client.json beside their character_state.json): folder key, Steam id, player id, name, items and stacks held, last seen and in which world, whether they are in this world now. A joiner gets theirs back only when Steam id AND player id both match; a match on one only starts them fresh in a folder of their own.", "client_saves" ),
		new( "Player", "character_state", "[steamid]", "Prints a saved character file on this machine (players/<steamid>/character_state.json): what the bag, hotbar, paperdoll and augments hold, health, stamina, food and status effects, when and in which world it was written. Your own when no id is given.", "character_state" ),
		new( "Hacks", "swing", "[holdSeconds]", "Click the primary attack and hold it this long; let go between the light and the heavy windup (e.g. 0.75) it is a charged light, held to the heavy windup (e.g. 1) a heavy. A click mid-swing queues one follow-up.", "swing 0.7" ),
		new( "Hacks", "block", "[holdSeconds] [L|R|U]", "Hold the block action (Attack2) as a mouse would — guard checks. A side aims your guard there first (scripts driving a joined client, Tools/client_test).", "block 0.4 L" ),
		new( "Hacks", "input_hold", "<action> [seconds]", "Hold any control action (Forward, Left, Run, Attack2 ...) this long as its key would, through GameInput - wingsuit steering / powered thrust from the editor. input_hold none lets go.", "input_hold run 5" ),
		new( "Hacks", "jump_press", "", "Press Jump once as its key would - drive an airborne ledge grab / air hop / wingsuit deploy from the editor.", "jump_press" ),
		new( "Hacks", "tame_nearest", "", "Host / offline: the nearest hand-tameable animal (the fox) is tamed as if it ate from your hand - owned by you (saved by your player key) and following. R on it toggles Follow / Stay.", "tame_nearest" ),
		new( "Hacks", "tame_list", "", "Every tamed animal: name, order (Follow / Stay), AI state, owner key and pawn, fighting / retreating, health, distance to you, stay spot, dormant.", "tame_list" ),
		new( "Hacks", "sneak", "[holdSeconds]", "Hold the crouch / sneak action as a key would — taming offers (crouch + food in hand), sneak footsteps.", "sneak 20" ),
		new( "Hacks", "status", "<effectId> <seconds>", "Apply a buff / debuff from status_effects.json to your pawn (onFire burns 2 HP/s like a campfire); 0 removes it; 'status clear' drops all. (Engine owns a 'status' command — if nothing happens, this one lost the name.)", "status poisoned 10" ),
		new( "Hacks", "spawnPatrolBot", "", "Host drops a patrol bot 3 m in front of your pawn (Medusa Eye / Hackd testing).", "spawnPatrolBot" ),
		new( "Hacks", "spawnHowler", "", "Host drops a Howler (hooded feral scout) 3 m in front of your pawn.", "spawnHowler" ),
		new( "Hacks", "spawnRager", "", "Host drops a Rager (war-painted feral brute, 115 % size) 3 m in front of your pawn.", "spawnRager" ),
		new( "Hacks", "spawnFeral", "<slinger|slasher|spitter|mangler|welder|hauler>", "Host drops one of the draft ferals or robots 3 m in front of your pawn.", "spawnFeral slinger" ),
		new( "Hacks", "bee_swarm", "", "Host lets a bee swarm loose 8 m in front of your pawn (what a destroyed wild hive releases): it flies at the nearest player, stings whoever is inside it (stung: 3 HP/s for 5 s) and disperses once its player is 15 m away.", "bee_swarm" ),
		new( "Hacks", "hive_honey", "[n]", "Host sets the honey in the nearest built hive box (no argument fills it to 10).", "hive_honey 4" ),
		new( "Hacks", "station_finish", "", "Host finishes every item in progress on the nearest built drying rack or roasting spit (hide -> leather, raw meat -> roasted).", "station_finish" ),
		new( "Hacks", "furnace_fill", "[ore]", "Host empties the nearest built furnace and puts this much iron ore in (no argument fills it to 20); it smelts 2 ore into an ingot every 10 s.", "furnace_fill 6" ),
		new( "Hacks", "thermalView", "true|false", "Host only, applies to everyone: force the Thermal Eye post-process on / off.", "thermalView true" ),
		new( "Hacks", "strata_fill", "[amount]", "Host: your strata charge to full, or to this much (needs a Strata Battery installed). Augments spend it: triggers 70, utility switch-ons 25, silly 5; it recharges 2/s.", "strata_fill" ),
		new( "Hacks", "strata_battery", "[0|1]", "Host: install (full charge) or take out your Strata Battery without the item; no argument flips it. Without it no augment can be paid for, activated or work, and the strata bar is hidden.", "strata_battery 1" ),
		new( "Hacks", "augments_all", "[0|1]", "Host only, applies to everyone: the augment station lists and crafts every augment the data keeps hidden (all but the six early ones), so the rest can be tried. Pair it with recipes_show_all 1, freeAugments true and strata_battery 1. No argument prints it.", "augments_all 1" ),
		new( "Hacks", "freeAugments", "true|false", "Host only, applies to everyone: enhance / Augment cost nothing. No argument prints the state.", "freeAugments true" ),
		new( "Hacks", "devSupply", "true|false", "Host only, applies to everyone: unlock the dev supply: a full, never-emptying stack of every resource and crafting ingredient. No argument prints the state.", "devSupply true" ),
		new( "Hacks", "devSupplyOpen", "", "Open / close the dev supply next to your bag (the Dev supply control does the same; it has no key by default). Needs devSupply true.", "devSupplyOpen" ),
		new( "Hacks", "allCrafting", "true|false", "Host only, applies to everyone: every known recipe craftable anywhere and free (recipes_show_all lists the unknown ones too), and the hoe's Raise costs no dirt and Cobblestone no stone (the prefab flag Free Materials on PlayerTerraform does the same before runtime). No argument prints the state.", "allCrafting true" ),
		new( "Hacks", "recipes_show_all", "[0|1]", "Everyone (host only): crafting, build hammer and augment station menus list every recipe, or only the ones this player has discovered (Settings > Dev tools > Show all recipes; off by default). The host lets the player use what is listed. No argument prints it.", "recipes_show_all 1" ),
		new( "Hacks", "recipes", "", "Recipe discovery for this player: each group of data/recipe_discovery.json found / awarded / not yet, awards, item history size, ids the JSON names that exist nowhere, recipes in no group.", "recipes" ),
		new( "Hacks", "recipe_award", "<recipe or group id>", "The quest / achievement backdoor by hand: this player learns one recipe (crafting recipe, build piece or augment id) or a whole discovery group, with the unlock popup.", "recipe_award basic_wingsuit" ),
		new( "Hacks", "recipe_revoke", "<id>|all", "Undo a recipe_award; 'all' wipes this player's item history, awards and popups seen (a fresh character's recipe view).", "recipe_revoke all" ),

		// ---- terrain
		new( "Terrain", "terrain_cam", "<x> <y> <z> [pitch] [yaw]", "Park the fly camera at world metres looking along pitch / yaw (pitch + = down).", "terrain_cam 0 0 300 10 0" ),
		new( "Terrain", "world_find", "<kind> [radius m] [park]", "Nearest generated wheat / boulder / rock / levite (vein sites) / any forage kind, camp sites, poi (the structures of data/pois.json) or crashed_pod, from the camera (the scatter's own planner, read-only); park = fly camera to the nearest.", "world_find spire 1500 park" ),
		new( "Terrain", "terrain_fly", "[m/s] [seconds]", "Fly the fly camera level along its heading at a fixed speed (default 55 m/s ≈ 120 mph for 20 s) — perf runs; terrain_fly 0 stops.", "terrain_fly 55 30" ),
		new( "Nav", "nav_stream_request", "0|1", "Streamed terrain chunk nav bakes: 1 = incremental RequestTilesGeneration (default, no hitch), 0 = synchronous GenerateTiles from physics (A/B).", "nav_stream_request 0" ),
		new( "Terrain", "terrain_horizon", "0|1", "Hide / show the horizon tier (the whole-world coarse terrain past Far View Distance).", "terrain_horizon 0" ),
		new( "Terrain", "terrain_far", "0|1", "Toggle the distant terrain tier (rebuilds it).", "terrain_far 0" ),
		new( "Terrain", "flash_probe", "[seconds] [ignoreSeconds]", "Per-frame image-change readout of the main camera (abrupt change %, change-and-return %); writes the worst frame pair and the frames around the worst vanish-and-return as PPM to the data folder; spikes in the first ignoreSeconds are not recorded. 0 stops.", "flash_probe 26 6" ),
		new( "Terrain", "terrain_stream_offset", "[m/s] [seconds] [startMeters]", "Move the STREAM origin along the camera heading while the camera stays parked (start negative = behind, so the load edge sweeps through the view) — chunk hand-overs happen in front of a still camera for the flash probe; 0 resets.", "terrain_stream_offset 55 20 -700" ),
		new( "Terrain", "terrain_stream_radius", "[chunks] [margin]", "Set the live stream radius / unload margin (flash probe rigs: 5 = hand-over at 320 m, past the elm's LOD3 switch).", "terrain_stream_radius 5 1" ),
		new( "Terrain", "far_tree_match", "[cards|ring] [save] [apply elm|conifer] | reload", "Measure two tree tiers at the same spots, one drawn everywhere at a time: cards = LOD3 ring vs far impostor cards beyond 600 m (the default); ring = real trees vs the ring. Mean colour per band and cards/ring per channel, 1.000 = an invisible pop; save writes data/fartreematch_{x,y,z}.ppm; apply moves one species' colour key at the current sun elevation and prints the rows for data/far_card_light.json (cycle paused, one species in view, 3-4 runs); reload re-reads that file.", "far_tree_match cards apply conifer" ),
		new( "Terrain", "far_trees", "0|1", "Far-tree ring (each tree's lowest LOD past the loaded chunks) on / off, live — the fps bisect for the far forest.", "far_trees 0" ),
		new( "Terrain", "terrain_tp_river", "[index] [mid|source|mouth]", "Park the fly camera over river N (middle, source or mouth) looking downstream; no argument lists the rivers.", "terrain_tp_river 2 source" ),
		new( "Terrain", "sea_tune", "<swell m> [chop m]", "Set the live sea Swell / Chop Amplitude (component values, not saved).", "sea_tune 3 0.5" ),
		new( "Terrain", "terrain_tp_lake", "[nth] [height m] [back m]", "Park the fly camera over the nth-nearest lake shore, looking across the water.", "terrain_tp_lake 2 40 60" ),
		new( "Terrain", "river_mouth", "[n] [back m] [height m] [side m]", "List river mouths (lake / ocean); with n, park the fly camera upstream of mouth n looking across it.", "river_mouth 3 70 25" ),
		new( "Terrain", "river_join_probe", "", "Every river confluence: which river flows into which, where it ends, and the water strip's confluence fade at its last segment ends.", "river_join_probe" ),
		new( "Terrain", "river_surface_probe", "<x> <y> [radius m]", "River segments near a point: river, levels, half widths, and whether the water surface has each one (chunk-owned, far set, open-water cut).", "river_surface_probe 18580 1080 80" ),
		new( "Terrain", "terrain_coast_scan", "[step m] [band m] [min step m]", "Walk every coast (ocean rim + all lakes) on a grid and list height cuts — a rise much steeper than the ground either side, grouped into sites, worst 25 and how many drop to water level. Finds square cuts near water.", "terrain_coast_scan 4 300 1" ),
		new( "Terrain", "terrain_paint_line", "<x0> <y0> <x1> <y1> [points]", "Along a line: height, bed or not, resolved biome, land weights, beach and wet per point (the terrain splat inputs) — finds what makes a band or step in the ground colour.", "terrain_paint_line -1100 -1000 -900 -1000 12" ),
		new( "Terrain", "terrain_bank_probe", "<x> <y>", "Shore inputs at a point: lake mask, open-water threshold, metres to the shore, height before rivers and the river hit (why the ground near water sits where it does).", "terrain_bank_probe -6214 8360" ),
		new( "Terrain", "terrain_paint_probe","[radius m]", "Group lake-bed points round the camera by resolved biome and print their average splat weights, wet, beach and bed height.", "terrain_paint_probe 1500" ),
		new( "Terrain", "sea_probe", "", "The sea / lake under the camera: depth, openness, wind, swell + chop settings and the wave height there right now.", "sea_probe" ),
		new( "Terrain", "terrain_river_check", "[index]", "Measure river N (all when omitted): water level vs ground along the centre line and banks, deepest bed, rim height above the water, carve gaps, water under the ground, and the steepest stretch (where the rapids are).", "terrain_river_check" ),
		new( "Terrain", "terrain_river_trees", "[index]", "Re-plan the large trees on every chunk river N crosses and count the ones standing in its channel (first five with their sample now).", "terrain_river_trees 5" ),
		new( "Terrain", "terrain_probe", "<x> <y> [halfSpan] [step]", "Print pipeline heights on a cross through the point (default ±6 m every 0.5 m).", "terrain_probe 120 -40" ),
		new( "Terrain", "terrain_seams", "[minGapM]", "Compare every loaded chunk's meshed border with its neighbours' and log the steps of at least minGapM (default 0.5) with each side's LOD, water flag and fine-border sides — for walls where a river crosses a chunk border.", "terrain_seams 0.5" ),
		new( "Terrain", "terrain_tp_biome", "[biome] [mode] [minStep]", "Fly to the nearest patch of a biome (redwood, clover, dunes, mountain …).", "terrain_tp_biome redwood" ),
		new( "Voxel", "voxel_dig", "[r] [x y z]", "voxelTest / terrainTest: dig a flat round puck of radius r m (default 1.5) at world metres x y z, or where the camera looks (terrainTest swaps the touched 64 m chunk for voxel ground).", "voxel_dig 2" ),
		new( "Voxel", "voxel_fill", "[r] [x y z]", "voxelTest / terrainTest: fill a puck of ground of radius r m at x y z, or where the camera looks.", "voxel_fill 1" ),
		new( "Voxel", "voxel_flatten", "[r] [x y z]", "voxelTest / terrainTest: the rake, flat — level the ground within r m (default 2.5) to the surrounding surface height: a hole fills, a lump is cut (Reload / R in play; F swaps flat / slope).", "voxel_flatten 3" ),
		new( "Voxel", "voxel_slope", "[r] [x y z]", "voxelTest / terrainTest: the rake, slanted — lay the ground within r m on the surrounding slope, 45 degrees at most.", "voxel_slope 3" ),
		new( "Voxel", "voxel_chip", "[r] [depth]", "voxelTest / terrainTest: the pickaxe's stroke where the camera looks - a disc of radius r m (default 0.6) lying on the surface, cut depth m (default 0.3) into it. In play the equipped pickaxe does this on Attack1.", "voxel_chip 0.6 0.3" ),
		new( "Voxel", "voxel_paint", "<grass|bare|tilled|cobble> [r] [circle|square] [x y z]", "voxelTest / terrainTest: the hoe's paint - the ground inside r m (default 1.5; a square of side 2 r with square) becomes the biome's grass, bare soil, dark tilled soil (seeds sow on it) or cobblestone (the rock tile); no clutter on any of the three, at world metres x y z or where the camera looks. In play the hoe menu (Attack2) picks it, F swaps circle / square; Cobblestone costs 1 stone there.", "voxel_paint cobble 2 square" ),
		new( "Voxel", "voxel_raise", "[r] [h] [circle|square]", "voxelTest / terrainTest: the hoe's raise where the camera looks - the ground inside r m (default 1.5) comes up by one layer h m thick (default 0.25), following the slope. In play the hoe menu's Raise costs dirt.", "voxel_raise 1.5 0.25 square" ),
		new( "Voxel", "voxel_brush", "<r>", "voxelTest / terrainTest: set the digger's brush radius (m) for Attack1 dig / Attack2 fill.", "voxel_brush 2.5" ),
		new( "Voxel", "voxel_info", "", "voxelTest: the field; terrainTest: the voxel columns — chunks drawn, vertices, saved edits, build queue and the last build times.", "voxel_info" ),
		new( "Voxel", "voxel_probe", "<x> <y> [axis]", "Trace straight down either side of a line through world metres x y (default along y = const; axis x: along x = const) and log the hit object, ground z and normal — for checking a seam between voxel columns.", "voxel_probe 38 28" ),
		new( "Voxel", "voxel_reset", "", "voxelTest: forget every saved edit and reseed the field; terrainTest: drop every voxel column and put the heightfield chunks back.", "voxel_reset" ),
		new( "Terrain", "terrain_dump_chunk", "[x] [y]", "Write the chunk under the point (or the camera) as an OBJ-style text file to the data folder.", "terrain_dump_chunk 0 0" ),
		new( "Terrain", "terrain_ledge_diagonals", "0|1", "Toggle the ledge-aware triangulation for A/B dumps.", "terrain_ledge_diagonals 0" ),
		new( "Terrain", "terrain_remote_ground", "", "Host: list remote players' ground anchors and the state of the chunks loaded around them.", "terrain_remote_ground" ),

		// ---- perf
		new( "Perf", "perf_bench", "[label]", "Start a timed benchmark run; perf_bench_stop prints the report.", "perf_bench grass300" ),
		new( "Perf", "perf_bench_stop", "", "Stop the benchmark and print / save its report.", "perf_bench_stop" ),
		new( "Perf", "perf_bench_baseline", "", "Copy the latest report to the baseline later runs compare against.", "perf_bench_baseline" ),
		new( "Perf", "perf_watch", "1|0", "One log line per second: frame time, chunk loads / remeshes / scatter flips, sun state, camera travel.", "perf_watch 1" ),
		new( "Perf", "perf_trees", "0|1", "Hide / show all terrain scatter (trees, saplings, rocks, sticks).", "perf_trees 0" ),
		new( "Perf", "perf_shadows", "0|1", "Sun / moon shadows off / on — the fastest way to see whether shadow passes are the cost.", "perf_shadows 0" ),
		new( "Perf", "perf_aimassist", "0|1", "Grapple aim assist on the local pawn (up to ~50 traces a frame while a grapple is equipped).", "perf_aimassist 0" ),
		new( "Perf", "perf_player", "hud|body|anim 0|1", "Switch one part of the local pawn off / on to bisect what the pawn costs.", "perf_player hud 0" ),
		new( "Perf", "perf_ai", "0|1", "Every enemy / animal brain and locomotion off / on (bodies freeze).", "perf_ai 0" ),
		new( "Perf", "perf_fov", "<degrees|0>", "Force the pawn camera's field of view (0 = back to the preference).", "perf_fov 60" ),
		new( "Perf", "perf_components", "", "Measure the local pawn's gameplay components one at a time (~1 s each) and print a table sorted by saving.", "perf_components" ),
		new( "Perf", "perf_ui", "0|1", "Every ScreenPanel (HUD, minimap, load screen host) off / on.", "perf_ui 0" ),
		new( "Perf", "perf_entity_anim", "0|1", "Every non-pawn skinned body's animgraph off / on (entities freeze in pose).", "perf_entity_anim 0" ),
		new( "Perf", "perf_terrain_shadows", "0|1", "The loaded terrain chunks' own shadow casting off / on.", "perf_terrain_shadows 0" ),
		new( "Perf", "perf_veg_objects", "0|1", "Scatter GameObjects alone hidden / shown — far ring and impostors keep drawing.", "perf_veg_objects 0" ),
		new( "Perf", "perf_far_ring", "0|1", "The instanced LOD3 far ring draw alone hidden / shown.", "perf_far_ring 0" ),
		new( "Perf", "perf_impostors", "0|1", "The far impostor cards alone hidden / shown.", "perf_impostors 0" ),
		new( "Perf", "perf_types", "[minCount]", "Disable every component TYPE in the scene in turn (1 s each, types with at least minCount instances, default 1) and print a table sorted by saving — where Update / Animation go.", "perf_types 5" ),
		new( "Perf", "pool_stats", "[reset]", "The local object pool (LocalObjectPool: rock debris and hit chips, arrow trails): per kind - parked / cap, out now, built new, reused (and % of takes), kept, dropped past the cap, lost. reset zeroes the counters.", "pool_stats" ),
		new( "Perf", "hud_profile", "0|1", "Per-frame cost of every pawn HUD sub-tick (pickups, wheel, build, minimap, passive readouts…), one line a second.", "hud_profile 1" ),
		new( "Perf", "perf_suite", "", "Mark's standard fps test (~45 s, hands off, fly camera, caps lifted): hover 3 m, 2 m at 55 m/s, 2 m at 5 m/s, 500 m at 55 m/s, 500 m straight down, pawn standing — PASS/FAIL table against 5.0 ms (200 fps).", "perf_suite" ),
		new( "Perf", "perf_scenario", "[1-6]", "Park the fly camera in that perf_suite row and HOLD it (row 6 spawns the pawn) so perf_cpu / perf_gpu / perf_bisect can dissect one row; perf_scenario 0 releases.", "perf_scenario 5" ),
		new( "Perf", "perf_bisect", "", "The fps routine: 3 s baseline, then FOV 60 / HUD / body / anim / crosshair / aim assist / AI / shadows / scatter / objects-only / far ring / impostors / chunk shadows / entity anim / UI / grass / wind off one at a time, 3 s each, table sorted by saving. Run as pawn and as fly cam, stand still (~40 s).", "perf_bisect" ),

		// ---- nav / AI
		new( "Nav", "nav_trace", "1|0", "Per-entity movement / breach / raid diagnostics in the console (off by default).", "nav_trace 1" ),
		new( "Nav", "nav_draw", "1|0", "Draw entity nav paths.", "nav_draw 1" ),
		new( "Nav", "nav_regen", "[extraHeight]", "Full nav regenerate with the ceiling raised (default +1500 u).", "nav_regen" ),
		new( "Nav", "nav_regen_local", "[halfExtent]", "Rebake only the tiles around the player (default 512 u).", "nav_regen_local" ),
		new( "Nav", "nav_radius", "[radius]", "Set the nav agent radius, then nav_regen.", "nav_radius 10" ),
		new( "Nav", "nav_show", "[radius]", "Draw walkable nav around the player for a few seconds (default 600 u).", "nav_show" ),
		new( "Nav", "nav_mode", "full|tiles|request", "How a structure change rebuilds nav.", "nav_mode tiles" ),
		new( "Nav", "nav_dig_delay", "seconds", "Dug / filled ground is rebaked into nav this long after the last stroke there (default 10, at most 45 s after the first). Then scavs walk tunnels on nav.", "nav_dig_delay 3" ),
		new( "Nav", "nav_probe", "", "Probe nav at the player's position and print what it finds.", "nav_probe" ),
		new( "Nav", "campRings", "[1|0]", "Draw the enemy camp wander / max-travel rings.", "campRings 1" ),
		new( "Nav", "boss_sites_list", "", "The fixed boss spots of this world (data/boss_sites.json: 10 Feral Chieftain spots in Clover Hills), nearest the camera first, with where each is and whether its boss stands, was killed (and when it comes back) or has not been stood this session.", "boss_sites_list" ),
		new( "Nav", "boss_spawn", "[id] [metersAhead]", "Host: a boss from data/bosses.json (default scav_warlord) on the ground ahead of the camera (default 15 m), in any scene; the world save keeps it and its form / hit points.", "boss_spawn scav_warlord 20" ),
		new( "Nav", "entity_memory", "", "Dump the host's chunk memory: entities that despawned far from every player (position, health, slot), restored when a player comes back.", "entity_memory" ),

		// ---- dungeon / cave
		new( "Dungeon", "dungeon_regen", "[seed]", "Rebuild the box dungeon (random seed when omitted).", "dungeon_regen 42" ),
		new( "Dungeon", "dungeon_floors", "[maxFloor|all]", "Limit how many floors are built.", "dungeon_floors 2" ),
		new( "Dungeon", "dungeon_info", "", "Print the current dungeon layout stats.", "dungeon_info" ),
		new( "Dungeon", "cave_regen", "[seed]", "Rebuild the cave chain (random seed when omitted).", "cave_regen 7" ),
		new( "Dungeon", "cave_info", "", "Print the cave layout stats.", "cave_info" ),
		new( "Dungeon", "cave_tp", "[top|bottom|junction|chamber|ledge] [index]", "Teleport to a cave landmark.", "cave_tp ledge 3" ),

		// ---- quests / map
		new( "Quests", "quests_list", "", "Print quest states.", "quests_list" ),
		new( "Quests", "quests_reset", "", "Reset all quest progress (the host also forgets which quest item rewards it paid, so a replayed chain pays again).", "quests_reset" ),
		new( "Quests", "quests_reset_one", "<questId>", "Send one quest back to the start for you now (its recipe rewards are forgotten and its items pay again); the rest keep their progress.", "quests_reset_one gearing_up" ),
		new( "Quests", "quests_complete", "[questId]", "Complete a live quest by hand and pay its rewards (recipes, items, the map tab) - for testing the chain. No id: the quest you track at the top of the screen (Settings > Dev tools > Complete quest does the same).", "quests_complete even_the_odds" ),
		new( "Quests", "quests_report", "<eventId> <match> <amount>", "Report a quest event by hand (\"\" for match when unused).", "quests_report entity_killed fox 5" ),
		new( "Map", "map_markup_clear", "", "Wipe your local map pins and pen strokes for this world.", "map_markup_clear" ),
		new( "Map", "map_markers", "[ferals|animals|camps|pois|levite|all] [0|1]", "Dev map markers for everyone (host only; Settings > Dev tools): live ferals and animals this machine has streamed in, and the seeded scav camp, POI (structures, landmarks, boss spots) and levite vein sites, spawned or not, on the map and minimap. No value toggles; no argument prints them.", "map_markers all 1" ),
		new( "Map", "map_discovery", "[on|off|reset]", "Dev fog of war: the map and minimap stay covered except within 100 m of where you have been (toggle with no word; reset covers it again). Not saved yet.", "map_discovery on" ),
		new( "Map", "map_ping_test", "", "Ping your own position without the map or the middle mouse.", "map_ping_test" ),

		// ---- vehicles
		new( "Vehicles", "vehicle_spawn", "[pieceId] [metersAhead]", "Host spawns a vehicle ahead of you (vehicle_dune_buggy, vehicle_hover_platform, vehicle_pod_scooter, vehicle_skiff, vehicle_barge).", "vehicle_spawn vehicle_hover_platform 6" ),
		new( "Vehicles", "vehicle_blueprint", "[pieceId] [metersAhead]", "Host lays a vehicle down as a blueprint ahead of you, the way the hammer does (default vehicle_skiff).", "vehicle_blueprint vehicle_skiff 5" ),
		new( "Vehicles", "spawn_barge", "[metersAhead] [blueprint 0|1]", "Host spawns a finished Barge (or its blueprint with 1) far enough ahead that the 25 m hull clears you.", "spawn_barge 18" ),
		new( "Vehicles", "vehicle_build", "[part|all|pay]", "Nearest vehicle blueprint: build every part free (default), one part by index, or 'pay' = the next open parts out of your bag through the E path.", "vehicle_build pay" ),
		new( "Vehicles", "vehicle_crank", "[on|hold|off] [seconds]", "Nearest crank-started hover engine (the Skiff): on = rotor at speed at once, hold = turn the crank for that long (default 3.5 s; less than 3 s runs back down), off = pull the brake.", "vehicle_crank hold 1.5" ),
		new( "Vehicles", "vehicle_enter", "", "Enter the nearest vehicle.", "vehicle_enter" ),
		new( "Vehicles", "vehicle_exit", "", "Leave the vehicle.", "vehicle_exit" ),
		new( "Vehicles", "vehicle_fuel", "[units]", "Put fuel in the nearest vehicle (default 5; the Skiff takes none).", "vehicle_fuel 10" ),
		new( "Vehicles", "vehicle_drive", "[throttle] [steer] [seconds]", "Scripted drive input on the driven vehicle.", "vehicle_drive 1 0.5 3" ),
		new( "Vehicles", "vehicle_look", "<pitch> <yaw>", "Point the pawn's eyes (seat head-tracking check).", "vehicle_look 10 45" ),
		new( "Vehicles", "vehicle_hover", "[meters]", "Hover platform: set the target height, or print the hover readout (the Skiff: engine, rotor, crank / brake, idle timer).", "vehicle_hover 12" ),
		new( "Vehicles", "vehicle_info", "", "Print the nearest vehicle's state.", "vehicle_info" ),
		new( "Vehicles", "vehicle_damage", "[amount]", "Hit the nearest vehicle through its DamageReceiver.", "vehicle_damage 50" ),
		new( "Vehicles", "vehicle_stash", "[resourceId] [count]", "Drop a stack into the nearest vehicle's storage (wreck-drop test).", "vehicle_stash resource_woodBasic 5" ),
		new( "Vehicles", "vehicle_storage", "", "Open the nearest vehicle's storage box.", "vehicle_storage" ),
		new( "Vehicles", "vehicle_hullnet", "[slots]", "Hull net state of the nearest vehicle; with a number, REPLACE its storage with that many 1-stone slots (crate count test).", "vehicle_hullnet 10" ),
		new( "Vehicles", "vehicle_upgrade", "[id|all|clear]", "Ship upgrades of the nearest Skiff: list them, give one free (with its requirement), give all, or clear them.", "vehicle_upgrade bigger_hull" ),
		new( "Vehicles", "vehicle_tip", "[side|roof]", "Lay the nearest vehicle on its side or roof.", "vehicle_tip roof" ),
		new( "Vehicles", "vehicle_flip", "[roof|wheels|front|back]", "Press Flip on the nearest vehicle (optionally stand on a side first).", "vehicle_flip" ),
		new( "Vehicles", "vehicle_test", "", "Timed throttle / brake / reverse / turn / fuel script with logged numbers.", "vehicle_test" ),
		new( "Vehicles", "vehicle_demo", "", "Scripted showcase run with a chase camera (vehicle_spawn + vehicle_fuel first).", "vehicle_demo" ),
		new( "Vehicles", "scooter_demo", "[rampDegrees]", "Filmed pod scooter run from where it stands: kerb strip, kicker ramp with S held in the air, sweeps, brake; logs air time and tip. Needs ~70 m of open ground ahead.", "scooter_demo 20" ),
		new( "Vehicles", "vehicle_stow", "", "Fold the nearest foldable vehicle (the pod scooter) into its item in your bag.", "vehicle_stow" ),
		new( "Vehicles", "vehicle_deploy", "[itemId] [metersAhead]", "Unfold a folded-vehicle item from your bag onto the ground ahead (default the pod scooter; give it first).", "vehicle_deploy vehicle_pod_scooter_folded 2" ),
		new( "Vehicles", "vehicle_rolltest", "[mph] [turnSeconds] [steer]", "Full throttle to a speed, then a held steer; logs whether it rolled.", "vehicle_rolltest 60 2 1" ),

		// ---- props
		new( "World", "poi_spawn", "<id> [metersAhead] [yaw]", "Host stands one point of interest from data/pois.json ahead of the camera: a layout id (abandoned_shack / abandoned_cabin / abandoned_leanto) or a landmark id (crashed_pod).", "poi_spawn abandoned_cabin 15" ),
		new( "Props", "rumple_body", "[0|1]", "Draws players with Rumple's sculpted body (1) or the project's own body (0, the default), on the same skeleton and clips; no argument switches. This machine only.", "rumple_body 1" ),
		new( "Props", "player_model_demo", "[pace]", "Stands the project's own player body 3 m in front of the camera and runs every clip with the class's weapon in hand, name overhead; again removes it. Pace 2 = twice as slow.", "player_model_demo" ),
		new( "Props", "player_model_demo_hold", "[step or name] [rate]", "Keeps the demo body on one step (its number overhead, or a piece of its name) and plays it at the rate given (0.25 = quarter speed); a strike replays from its wind-up. No argument releases it.", "player_model_demo_hold jog 0.25" ),
		new( "Props", "pod_spawn","[metersAhead]", "Host stands a stasis pod on the ground ahead of you (default 4 m), door facing you - no flight.", "pod_spawn 3" ),
		new( "Props", "pod_door", "[open|close|toggle]", "Host swings the nearest stasis pod's door (default toggle).", "pod_door open" ),
		new( "Props", "pod_scooter", "[take|restock]", "Host takes the folded scooter out of the nearest stasis pod into your bag, or puts it back in the cradle.", "pod_scooter restock" ),
		new( "Props", "pod_test", "[count] [here]", "Host crash-lands this many empty stasis pods (default 10) around the spawn centre - or around you with here. Needs a StasisPodSpawner in the scene (terrainTest has one).", "pod_test 10 here" ),
		new( "Props", "pod_arrivals", "[0|1]", "Host only, applies to everyone: players arrive by crash-landing pod on their first spawn of the session (default 1). No argument prints it.", "pod_arrivals 0" ),
		new( "Hub", "hub", "", "Host: go to the hub (spawned 3 km above the world the first time) as if through a portal where you stand; the fountain brings you back here.", "hub" ),
		new( "Hub", "hub_tokens", "[amount]", "Host: set your hub tokens (the betting currency); no argument prints your tokens, arena record and stratagem best.", "hub_tokens 500" ),
		new( "Hub", "stratagem_reload", "", "Re-read data/stratagems.json (the Stratagem Hero codes).", "stratagem_reload" ),
		new( "Hub", "arena_layout", "[id|clear|reload]", "Host: list the arena layouts (data/arena_layouts.json) and what stands; an id stands that layout up on the arena floor now, clear takes it down, reload re-reads the file.", "arena_layout forts" ),
		new( "Hub", "arena_stands_info", "", "Host: the coliseum stands' rows, seats, how many are seated / waiting, and whether a match is live (spectators are seated only then).", "arena_stands_info" ),

		new( "Tests", "combat_test","", "Automated melee regression suite (play mode, testscene1): scripted fights, PASS/FAIL per case.", "combat_test" ),
		new( "Tests", "block_demo", "[time scale] [rounds] [hold s]", "Blocked-swing showcase (play mode, any scene): two scripted pawns 300 m up, the defender guarding each blow's side while the attacker throws right, left and overhead into it - the blade stops at the guard and springs back to the waist. Side camera BlockDemo_Camera for Tools/sbox_film.py; 0.25 = quarter speed; hold = seconds the guard stays held after each swing (1.6), longer to watch the held guard drop for Guard recovery after a block and rise again. Not a test.", "block_demo 0.25 1 6" ),
		new( "Tests", "swing_demo", "[time scale] [rounds] [view] [weapon id]", "Sword swing showcase (play mode, any scene): one scripted pawn 300 m up throws right, left and overhead light swings into the open air - the whole strike clip (draw, cut, follow-through, settle). Camera SwingDemo_Camera for Tools/sbox_film.py; view 0 front-right, 1 side, 2 behind, 3 front; weapon = any melee item id (default the demo sword; an axe shows which way the edge faces). Not a test.", "swing_demo 0.25 1 1 axe_iron" ),
		new( "Tests", "chamber_demo", "[time scale] [rounds]", "Chamber / parry window practice (play mode): a scripted pawn in front of you swings right, left and overhead at you; Chamber training is on while it runs, so the arrow turns blue when a mirrored tap chambers the blow (yellow when a block press parries, with Parry training on). 0.1 = a tenth of the speed. Not a test.", "chamber_demo 0.25" ),
		new( "Tests", "spark_demo", "[time scale] [rounds]", "Spark colours on real exchanges (play mode, any scene): two scripted pawns 300 m up - a plain block (white), the blocker's riposte landing and then guarded (green), a held chamber (blue); parry (yellow) once the timed parry exists. Side camera SparkDemo_Camera for Tools/sbox_film.py; each step logs the spark kind. Not a test.", "spark_demo 0.25" ),
		new( "Tests", "blade_test", "[item id text | fist]", "Weapon alignment suite (play mode): every melee item x light / heavy x left / right / up, level and looking 25 and 60 deg up and down (the standard swing round the resting camera, tipped past it). The blade the player model DRAWS against the blade the host SWEEPS (tip gap, angle), a spear's damaging part against its head length, the swing's pitch against the look rule, no bone stretched, no strike clip shown while the swing is still held, and a blade's edge leading its cut. With a text: only the items whose id contains it, and every frame logged.", "blade_test club" ),
		new( "Tests", "anim_test", "[scenario text]", "Sword animation anatomy suite (play mode): rests, shoulder swaps, look sweep, every attack; PASS/FAIL per scenario. With a text: logs every frame of the scenarios whose name contains it.", "anim_test" ),
		new( "Tests", "inventory_test", "", "Item authority suite (play mode, any scene): drives the host side of bag / hotbar / chest / paperdoll / augment drag-and-drop and checks nothing is created, copied or overwritten; PASS/FAIL per case.", "inventory_test" ),
		new( "Vehicles", "grapple_tow", "[off]", "Hook the local pawn to the nearest vehicle through the host attach (lends a grapple when the slot is empty) so a tow behind vehicle_drive can be filmed from the editor; off lets go. Host / offline.", "grapple_tow" ),
		new( "Vehicles", "grapple_mover", "[m/s|off]", "Host / offline: a grapple-tagged 2 m box with no rigidbody 10 m ahead and 5 m up, sliding 12 m back and forth across the view (default 4 m/s; network-spawned so a client can hook it too) - a hook on it must stay on the box, not in the air. With boxes up, a number re-times them (0 parks); off removes them.", "grapple_mover 6" ),
		new( "Vehicles", "grapple_anchor", "", "Every pawn with a rope: where it is tied as THIS machine sees it (world point / ridden body / bone / object, and whether this machine has that object: Found, NotHere = a machine-local copy, Lost), the anchor's position, and on the driver whether the rope is the tow rope or the fixed-anchor swing. Run on the host and a client to compare.", "grapple_anchor" ),
		new( "Tests", "grapple_test", "", "Grapple on players + landing skip + vehicle tow + object anchor suite (play mode, any scene): two scripted pawns on a floor high above the scene - 1 s tether, half speed while hooked, grappler keeps full speed, rope stretches; skips after a rope release vs a plain landing; a pawn hooked to a driven body rides at its speed on the ground, slings outside a turn and stands again when it stops; a hook on a moving block with no body stays on the block, pulls the pawn after it, swings like a fixed anchor once it stops and lets go when it is switched off; a static collider keeps a world point. PASS/FAIL per case.", "grapple_test" ),
		new( "Tests", "dig_test", "", "Scav dig + tunnel nav suite (play mode, terrainTest or main): digs a room 7 m under the ground near the camera with a godmode test pawn in it, one scav digs in from 14 m away; then the tunnel must get nav (surface to room and back, Complete) and the scav must follow the pawn up and down it on nav without digging. Not saved to the world. PASS/FAIL per case, 2-5 min.", "dig_test" ),

		// ---- playtest logger
		new( "Playtest", "playtest_log", "[0|1]", "Host: the playtest logger on (a new <steam name>_<date_time>_v<build>.jsonl under data/2Tgames/playtest/) or off. Hits, kills with time-to-kill and the killer's pools, player damage and deaths, stamina empties, 2 s vitals samples, blocks, grapple attach / detach with speed and distance, crafts, builds, item gains, pawn positions, joins / leaves, each client's fps and menu time. No argument prints the state. Tools/playtest_report.py reads the file.", "playtest_log 1" ),
		new( "Playtest", "playtest_mark", "<text>", "Drop a marker line in the running playtest log; quote more than one word.", "playtest_mark \"toys unlocked\"" ),
		new( "Playtest", "duel_bots", "[styleA] [styleB] [rounds] [humanA] [humanB] [weapon] [stamina 0|1]", "Host / offline, play mode: two human-like duel bots fight rounds 300 m up (styles spammer / blocker / counter / mixed, people casual / average / experienced from data/duel_bots.json; default spammer vs blocker, 10 rounds, average people, club_wood). They see a swing only when the red marker would show it and answer after a human reaction time. Playtest mode on while it runs; stamina 1 makes their swings cost stamina like a scav's. Report + events in data/2Tgames/playtest/duel/.", "duel_bots spammer counter 20" ),
		new( "Playtest", "duel_matrix", "[rounds] [human] [weapon] [stamina 0|1]", "Host: every duel style against every duel style (mirrors included), rounds each, one report: is spamming the best plan, which swings cannot be reacted to, which are trivial.", "duel_matrix 8 average" ),
		new( "Playtest", "duel_people", "[style] [rounds] [weapon] [stamina 0|1]", "Host: casual / average / experienced duel bots against each other in one style, to see how much reaction speed decides a fight.", "duel_people mixed 8" ),
		new( "Playtest", "duel_feral", "[style] [rounds] [human] [level] [weapon]", "Host: a duel bot against a feral scav at that difficulty level (1-7) on the ground 30 m in front of you; the scav runs its normal brain.", "duel_feral blocker 6 average 1" ),
		new( "Playtest", "duel_stop", "", "Ends a running duel run, removes its fighters and writes its report.", "duel_stop" ),
		new( "Playtest", "duel_report", "", "Writes the running duel run's report now (it is also written when the run ends).", "duel_report" ),
		new( "Playtest", "duel_reload", "", "Re-reads data/duel_bots.json (the duel bots' people and play styles).", "duel_reload" ),
		new( "Playtest", "bot_start", "", "Host / offline: the playtest bot takes over YOUR pawn and plays like a person (keys and the view, E on what is under the reticule): gathers, builds a hut with a bench and a bed, crafts up to the leather armor, does the quests in order, sleeps at night, builds and rides the skiff, explores. It only knows what it has seen and goes back to places it remembers. Run it on the test character with playtest mode on. Also on the Dev tools page.", "bot_start" ),
		new( "Playtest", "bot_stop", "", "Stops the playtest bot and writes its report.", "bot_stop" ),
		new( "Playtest", "bot_status", "", "One line on what the bot is doing: activity, biome, how many things it has seen and how many places it remembers.", "bot_status" ),
		new( "Playtest", "bot_report", "", "Writes the bot's report now (it also writes every 5 minutes and on stop): data/2Tgames/playtest/bot/bot_<date_time>_v<build>.md + .json - every animal, feral, camp, POI and resource it saw (distinct, encounters, per hour, first seen, biome), quests, firsts, time spent, what held it up.", "bot_report" ),
		new( "Playtest", "bot_memory", "[filter]", "What the bot remembers and where: home, bench, bed, skiff and every kind of spot (node:resource_woodBasic, tree, animal:whitetail, feral:scav, camp, poi, loot …) with the nearest three.", "bot_memory animal" ),
		new( "Playtest", "bot_biome", "[CloverHills|any]", "The biome the bot keeps to (Clover Hills by default): it explores, remembers and counts only inside it. No argument prints it.", "bot_biome any" ),
		new( "Playtest", "bot_jobs", "[job,job,...]", "Tests the bot's jobs one at a time (all 18 in order with no argument: wood, stone, fiber, club, hammer, hut, fire, bed, hunt, rack, leather, armor, grapple, pin, sleep, skiff, ride, explore). A job stuck past its time limit saves the world and the player and the list moves on; the report has a Jobs table.", "bot_jobs hut,bed,skiff" ),
		new( "Playtest", "bot_job", "<job>", "One bot job by itself (names as bot_jobs). No argument lists them.", "bot_job hut" ),
		new( "Playtest", "bot_resume", "", "After loading a save the bot wrote when it was stuck: picks its home back up and tries this world's stuck jobs again, marking the ones that pass as resolved.", "bot_resume" ),
		new( "Playtest", "bot_fresh", "", "At the main menu with the test character on: a brand-new test character for the next bot run. Its files move to an archive folder beside it and its quests and learnt recipes are wiped.", "bot_fresh" ),
	];

	[ConCmd( "help" )]
	public static void ConCmdHelp( string filter = "" ) => Print( filter );

	/// <summary>Alias — the engine may already own 'help'.</summary>
	[ConCmd( "commands" )]
	public static void ConCmdCommands( string filter = "" ) => Print( filter );

	static void Print( string filter )
	{
		filter = (filter ?? "").Trim();
		var any = false;
		string group = null;
		foreach ( var row in Rows )
		{
			if ( filter.Length > 0
			     && !row.Command.Contains( filter, StringComparison.OrdinalIgnoreCase )
			     && !row.Group.Contains( filter, StringComparison.OrdinalIgnoreCase )
			     && !row.What.Contains( filter, StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( row.Group != group )
			{
				group = row.Group;
				Log.Info( $"── {group} ──" );
			}

			var args = string.IsNullOrEmpty( row.Args ) ? "" : " " + row.Args;
			Log.Info( $"{row.Command}{args}\n    {row.What}\n    e.g. {row.Example}" );
			any = true;
		}

		if ( !any )
			Log.Info( $"[help] no command matches '{filter}'. Try: help wind, help perf, help vehicle." );
		else
			Log.Info( $"[help] {Rows.Length} project commands; 'help <word>' filters by name, group or description." );
	}
}
