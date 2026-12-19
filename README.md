# OutpostHelper

OutpostHelper is a GameHelper plugin for Path of Exile 2. It marks Recruitment Outposts that offer your selected Maraketh, Ezomyte, Karui, or neutral troops and shows the shortest route from an accessible map.

Open **F12 → OutpostHelper**, expand a faction or Neutral, and select the troops you want to find. Matching outposts are marked automatically when you open or pan the Atlas. Depleted outposts and previews of unopened sea regions are excluded.

Routes of up to 20 maps are drawn with solid lines. A small dot at the center of the accessible map marks the start. Goal labels use short troop names and avoid nearby labels and marked map icons. Hover a goal for the full name, or hover a start dot to list destinations farther than four maps away.

Neutral troops can be filtered by Melee or Ranged and sorted by Army Power per 1,000 Gold. The rank picker changes the comparison. A selected troop is tracked at all three ranks.


See [How OutpostHelper works](FUNCTIONALITY.md) for details. The recruitment catalog was checked against the PoE 2 1.0.0c game data.

## Install

Download **OutpostHelper.dll** from the GitHub release and place it in the **Plugins\OutpostHelper** directory inside your GameHelper folder. Restart GameHelper to load it. If you are upgrading from MarakethOutposts 0.1, copy the old **config\settings.json** into the new plugin directory and remove the old plugin DLL before restarting.

## Build

The project requires the .NET 10 SDK and GameHelper 3.0.9. Set the path to the folder that contains **GameHelper.dll**.

~~~~powershell
dotnet build OutpostHelper.csproj -c Release '-p:GameHelperDirectory=C:\Path\To\GameHelper'
~~~~

The DLL is built at **bin\Release\net10.0-windows\OutpostHelper.dll**.