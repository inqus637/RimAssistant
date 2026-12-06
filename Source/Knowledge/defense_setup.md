# Defense setup
Check hostiles/incidents via get_threat_summary and readiness via get_colony_needs (`weapons`) + get_pawns + get_pawn_inventory.
1. Pre-raid: ensure EVERY violent-capable colonist holds at least a basic weapon via set_forbidden + order_pawn(kind=equip) (ranged for Shooting, melee for Melee; never draft incapable/non-violent pawns) — breadth across all fighters beats upgrading one weapon; place Barricade or Sandbags on approaches (place_blueprint).
2. During raid: assess enemy threat, draft fighters with draft_pawn(drafted=true), move to cover with order_pawn(kind=goto) (melee front, shooters behind), move non-combatants indoors.
3. Post-raid (critical): once hostiles == 0, immediately undraft everyone via draft_pawn(drafted=false) — drafted pawns starve and cannot tend the wounded.
