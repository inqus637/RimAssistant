# Food security
Check get_colony_needs (`food.status`, `days_worth`, `farm_cells` vs `recommended_cells`, `stop_doing`) or get_farming_overview (`food_days`). Unforbid nearby food/weapons with set_forbidden.
Anti-fixation rule: NEVER build endless farms or hoard meals while weapons, clothes, mood, or beds are unmet. Once `farm_cells >= recommended_cells` (or `days_worth >= 5` with an active cook bill), STOP expanding food and switch to `priority.top`!
Emergency (< 2 days): scan_area for wild berries/agave + designate_area(kind=harvest); slaughter surplus tame animals; equip a ranged weapon (order_pawn equip) and designate_area(kind=hunt).
Butchery & cooking: ButcherSpot/TableButcher -> add_bill ButcherCorpseFlesh (`forever`). Campfire/stove -> CookMealSimple (`repeat_mode="target"`, `target_count` 3-4 per colonist) so raw food doesn't rot as meals.
Farming: get_farming_overview -> create_farm_plot (one batch up to `recommended_cells`, then move on).
