# Production chain
Check list_work_tables (`repeat_mode`, `target_count`, `suspended`) before adding bills so tables never get duplicates or runaway crafting, and verify recipes via lookup_defs(recipes, only_unlocked_by_research=true).
Bill mode rule: add_bill starts as repeat count — immediately call update_bill(bill_id, repeat_mode="target", target_count=N) for "Do until you have X" so pawns never burn all wood/steel/cloth on excess weapons or clothes; use `forever` ONLY for ButcherCorpseFlesh.
Anti-fixation: do NOT queue upgraded bows/armor while colonists lack basic food, climate gear, or roofed beds (check get_colony_needs).
Baseline targets:
- Meals (CookMealSimple): 3-4 per colonist.
- Weapons/Apparel: target exact unmet need (1/pawn), never extra stockpiles early.
- Stone blocks (growth): target 200-300 total.
Edit bills via update_bill, suspend_bill, reorder_bill, remove_bill, or clear_table_bills.
