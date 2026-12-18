# How OutpostHelper works

Open **F12 → OutpostHelper** in GameHelper. Expand **Maraketh**, **Ezomyte**, or **Karui**, then select the troops you want. **Select all** and **Clear selection** apply to the current faction. Selections from different factions can be combined and are saved in the plugin's **config/settings.json** file.

## Finding recruits

OutpostHelper finds **Conquerors_Endgame_Recruit** nodes in **GameUi.AtlasMaps** as the client loads them. The node contains a row index into the game's **ConquerorsAtlasRecruits** table. The catalog resolves each known row to a troop name and, when applicable, a **Veteran** or **Elite** rank. Selecting a troop also selects its supported ranks.

The plugin checks the loaded recruitment data about every 350 ms while the Atlas is open. Outposts that have been collected and troops outside the supported catalog are excluded. A game patch can change the structure or the order of the recruitment table.

## Finding and drawing routes

The plugin searches the game's **ConnectedGridPositions** graph from accessible maps. When routes are equally short, it prefers a starting map in the working area of the Atlas. It excludes previews of sea regions that still show an **Uncharted Waters** button.

The map count includes the starting map and all further maps before the outpost. A completed adjacent map makes the count **0 maps**. An outpost without a route in the loaded graph still shows the troop name when visible.

Routes of up to 20 maps are drawn to the outpost through the loaded graph. Visible nodes use their positions from the Atlas UI. For missing or off-screen widgets, the plugin estimates screen positions from nearby visible Atlas nodes and draws dashed segments. Lines are clipped to the Atlas window. An arrow at the last visible exit identifies the destination by troop name and map count. Panning toward the destination reveals more of the route.

| File | Purpose |
| --- | --- |
| [OutpostPlugin.cs](OutpostPlugin.cs) | Recruitment data, settings, labels, and rendering |
| [AtlasRoutes.cs](AtlasRoutes.cs) | Atlas graph and shortest paths |
| [AtlasProjection.cs](AtlasProjection.cs) | Screen position estimates for loaded nodes |
| [RecruitCatalog.cs](RecruitCatalog.cs) | Recruitment rows, ranks, and factions |