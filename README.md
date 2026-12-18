# OutpostHelper 0.2

**В разработке.** Плагин для GameHelper в Path of Exile 2. Подсвечивает на Атласе Recruitment Outposts с выбранными бойцами Маракетов, Эзомитов и Каруи.

В GameHelper откройте **F12 → OutpostHelper**, раскройте нужную фракцию и отметьте бойцов. При открытии Атласа плагин читает состав загруженных аутпостов и строит к каждому выбранному аутпосту путь с наименьшим числом переходов от доступной карты. Перемещение по Атласу подгружает новые узлы.

Справочник сверён с таблицей `ConquerorsAtlasRecruits` версии PoE 2 1.0.0c. После обновления игры соответствие кодов и названий может потребовать повторной сверки.

## Сборка и установка

Понадобятся .NET 10 SDK и установленный GameHelper 3.0.8.

```powershell
dotnet build OutpostHelper.csproj -c Release '-p:GameHelperDirectory=C:\Path\To\GameHelper'
```

Укажите папку с `GameHelper.dll`. Скопируйте `bin\Release\net10.0-windows\OutpostHelper.dll` в `Plugins\OutpostHelper` внутри этой же папки. При переходе с 0.1 можно перенести `config\settings.json` из папки `MarakethOutposts` в новую папку и убрать старую DLL из `Plugins`. Перезапустите GameHelper.
