# Power setup
Read grid output, draw, battery charge, generators, and unpowered devices via get_power_status.
Rules:
- Keep Batteries strictly under roof (place_in_room) — rain triggers short-circuit explosions.
- Generation reliability: SolarGenerator stops at night; WindTurbine (find_build_location outdoor_power / place_blueprint) needs clear wind zones free of trees/walls/roofs (you can safely place growing zones or solar panels inside wind zones). WoodFiredGenerator or wind+solar+battery fit early game; GeothermalGenerator anchors midgame.
- Check power surplus before adding heavy loads (SunLamp 2900W, heaters, electric worktables).
- Blackout triage: toggle_power off non-essential benches/lights (grid updates next tick); never shut off food freezers, heaters in frost, or active raid turrets.
