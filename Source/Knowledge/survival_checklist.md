# Survival triage checklist
Start with get_colony_alerts + get_colony_needs (`priority.top`, `stop_doing`). Never run all read tools at once.
Priority ladder (fix `critical` before `warning`, and NEVER over-invest in an `ok` tier while others fail):
1. Health: hostiles (get_threat_summary -> defense_setup), bleeding/downed (order_pawn tend), hypothermia/heatstroke.
2. Food: days_worth < 2 -> forage/hunt/butcher/cook; < 5 -> ONE farm up to recommended_cells + CookMealSimple target (3-4/colonist). STOP adding farms once farm_target_met or days_worth >= 5!
3. Weapons: arm violent-capable pawns (`unarmed == 0`) + >=1 ranged hunter (set_forbidden + order_pawn equip, or CraftingSpot). STOP crafting upgrades once all fighters have basic weapons while apparel/mood/beds lag.
4. Apparel: fix cold/heat exposure or nudity (order_pawn equip, or 1/colonist target bill).
5. Mood: prevent breaks (check worst_pawn_id via get_pawn_details): fix ground sleep, ate without table, cold rooms, tattered gear, missing joy.
6. Housing & benches: roofed beds >= colonists, livable temp, table+chairs, joy pin, separate kitchen/butcher, starter benches.
