# OutpostHelper 0.2.3

OutpostHelper is a GameHelper plugin for Path of Exile 2. It marks Recruitment Outposts that offer your selected Maraketh, Ezomyte, or Karui troops and shows the shortest route from an accessible map.

Open **F12 → OutpostHelper**, expand a faction, and select the troops you want to find. Matching outposts are marked automatically when you open or pan the Atlas. Depleted outposts and previews of unopened sea regions are excluded.

The troop name and number of maps appear at the outpost and the start of the route. The count includes the starting map. An outpost connected to a completed map shows **0 maps**. Route lines are drawn for paths of up to 20 maps. Solid lines use visible Atlas nodes. Dashed lines show estimated positions when the client has loaded the route but has no visible widget for a node. At the Atlas edge, an arrow identifies the destination if the route continues out of view.

See [How OutpostHelper works](FUNCTIONALITY.md) for details. The recruitment catalog was checked against the PoE 2 1.0.0c game data.

## Install

Download **OutpostHelper.dll** from the GitHub release and place it in the **Plugins\OutpostHelper** directory inside your GameHelper folder. Restart GameHelper to load it. If you are upgrading from MarakethOutposts 0.1, copy the old **config\settings.json** into the new plugin directory and remove the old plugin DLL before restarting.

## Build

The project requires the .NET 10 SDK and GameHelper 3.0.8. Set the path to the folder that contains **GameHelper.dll**.

~~~~powershell
dotnet build OutpostHelper.csproj -c Release '-p:GameHelperDirectory=C:\Path\To\GameHelper'
~~~~

The DLL is built at **bin\Release\net10.0-windows\OutpostHelper.dll**.