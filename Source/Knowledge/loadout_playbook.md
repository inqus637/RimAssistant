# Loadout playbook
Read: get_colony_needs (`weapons`, `apparel`) -> get_pawns -> get_pawn_details (traits Brawler/Nudist/Bloodlust, skills >= 6, mood_sources) -> get_pawn_inventory (`violent_capable`, `comfy_temp_min/max`, `has_tattered`, `has_tainted`) -> get_zone_analysis + get_weather. Clear set_forbidden first.
Tier 1 (survival minimum — STOP here if clothes, mood, or beds are unmet):
- Weapons: arm every `violent_capable` pawn (order_pawn equip; never draft/arm non-violent) + >=1 non-explosive ranged hunter. Any basic weapon (Bow_Short/club/knife) satisfies Tier 1; NEVER craft upgrades while `stop_doing` lists `upgrade_weapons`.
- Apparel: cover nudity (non-Nudist), replace tainted/tattered (<50%), and match comfy temp to weather (<10C Parka+Tuque; >30C Duster+CowboyHat; mild BasicShirt+Pants).
Bills: check list_work_tables first; add_bill -> update_bill(repeat_mode="target", target_count=unarmed or 1/pawn), never forever.
Tier 2 (growth only): HeavySMG/AssaultRifle/ChainShotgun, LongSword/Mace, FlakVest + helmet.
