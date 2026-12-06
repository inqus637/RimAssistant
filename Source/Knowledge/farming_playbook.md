# Farming playbook
Loop: get_farming_overview -> pick seed_x/seed_z from patches -> create_farm_plot. Never sow sand.
Anti-fixation cap: stop adding food farms once total food cells reach `recommended_cells` (~22/colonist year-round, ~35 short season) so labor stays free for weapons, clothes, and shelter. Prefer 2-3 separated plots (40-60 cells, >= 4 cells gap) over one giant field; shrink excess fields with manage_farm resize if sowing lags.
Crops:
- Low food (< 5d): Plant_Rice on rich_140 or normal_100 (fastest yield).
- Gravel (gravel_70): Plant_Potato tolerates poor fertility far better than rice.
- Stable (>= 7d food, >= 30d season): shift part to Plant_Corn (low labor).
- Cotton/Healroot (Plants >= 8): small 15-25 cell plots only after survival priorities 1-6 are ok.
Biomes/crises: open_farming_viable=false -> forage/hunt; SunLamp greenhouse (allow_roofed: true) only if spare power >= 3000W. Blight -> cut_blighted; frost < 4d -> toggle_sowing false + force_harvest.
