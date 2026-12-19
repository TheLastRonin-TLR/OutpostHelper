# How OutpostHelper works

Open **F12 → OutpostHelper** in GameHelper. Expand **Maraketh**, **Ezomyte**, **Karui**, or **Neutral**, then select the troops you want. **Select all** and **Clear selection** apply to the current faction. For Neutral, filter by **Melee** or **Ranged**, sort by name or **Best value**, and use **Select shown** to select the filtered list. Best value orders by Army Power per 1,000 Gold, then by Power per recruit. The selected comparison rank changes the displayed Power and ratio. Troop selections apply to all three ranks.

Selections from different groups can be combined and are saved in the plugin's **config/settings.json** file.

## Finding recruits

OutpostHelper finds **Conquerors_Endgame_Recruit** nodes in **GameUi.AtlasMaps** as the client loads them. The node contains a row index into the game's **ConquerorsAtlasRecruits** table. The catalog resolves each known row to a troop name and, when applicable, a **Veteran** or **Elite** rank. Selecting a troop also selects its supported ranks.

The plugin checks the loaded recruitment data about every 350 ms while the Atlas is open. Outposts that have been collected and troops outside the supported catalog are excluded. A game patch can change the structure or the order of the recruitment table.

## Finding and drawing routes

The plugin searches the game's **ConnectedGridPositions** graph from accessible maps. When routes are equally short, it prefers a starting map in the working area of the Atlas. It excludes previews of sea regions that still show an **Uncharted Waters** button.

The map count includes the starting map and all further maps before the outpost. A completed adjacent map makes the count **0 maps**. An outpost without a route in the loaded graph still shows the troop name when visible.

Routes of up to 20 maps use continuous solid lines. Visible nodes use their Atlas widget positions. If a widget is missing, the plugin estimates its position from the current Atlas projection when enough anchors are available. It clips segments to the Atlas window and marks the last visible exit when a route leaves the screen.

A dot at the center of the accessible map marks the start. For routes of up to four maps the troop name appears at the goal only. For longer routes, hover the start dot for the destination list. Goal labels use shortened names and try positions around the marker to avoid other labels and marked icons. A goal whose label has no free space still shows its marker and full name on hover.


| File | Purpose |
| --- | --- |
| [OutpostPlugin.cs](OutpostPlugin.cs) | Recruitment data, settings, labels, and rendering |
| [AtlasRoutes.cs](AtlasRoutes.cs) | Atlas graph and shortest paths |
| [AtlasProjection.cs](AtlasProjection.cs) | Screen position estimates for loaded nodes |
| [RecruitCatalog.cs](RecruitCatalog.cs) | Recruitment rows, ranks, and factions |