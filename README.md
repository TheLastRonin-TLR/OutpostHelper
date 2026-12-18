# OutpostHelper 0.1

**В разработке.** Плагин для GameHelper в Path of Exile 2. Подсвечивает на Атласе Recruitment Outposts Маракетов с выбранными типами бойцов.

В GameHelper откройте **F12 → MarakethOutposts** и отметьте нужных бойцов. Наведите курсор на аутпост и дождитесь строки **Recruits**. Плагин запомнит его состав на текущем Атласе. Опция **Show outposts with unknown recruits** отмечает аутпосты, состав которых ещё предстоит проверить.

## Сборка и установка

Понадобятся .NET 10 SDK и установленный GameHelper 3.0.8.

```powershell
dotnet build MarakethOutposts.csproj -c Release '-p:GameHelperDirectory=C:\Path\To\GameHelper'
```

Укажите папку с `GameHelper.dll`. Скопируйте `bin\Release\net10.0-windows\MarakethOutposts.dll` в `Plugins\MarakethOutposts` внутри этой же папки и перезапустите GameHelper.
