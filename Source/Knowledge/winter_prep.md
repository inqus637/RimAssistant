# Winter preparation
Trigger: Autumn or < 10-15 days before freezing temperatures (get_weather, get_farming_overview).
1. Food (>= 15 days buffer): hunt wild animals, run manage_farm(force_harvest) on harvestable crops before frost, and manage_farm(toggle_sowing, allow_sow=false) so pawns don't waste labor on doomed sowings.
2. Clothing: verify HandTailoringBench/ElectricTailoringBench + recipe defNames via lookup_defs(recipes), then queue Make_Apparel_Parka and Make_Apparel_Tuque with update_bill(repeat_mode="target") to match colonist count.
3. Heating & insulation: check roof/wall integrity via audit_colony_buildings/get_rooms, place Heater or Campfire via place_in_room, and connect adjacent rooms with Vent (place_in_room / modify_room connect_room).
4. Power: winter daylight drops solar output — add WoodFiredGenerator (with wood reserve), WindTurbine, or GeothermalGenerator via get_power_status.
