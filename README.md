# ModUpdater

<img src="docs/icon-preview.png" alt="ModUpdater-Icon" width="96" align="right">

Der **ModUpdater** hält Chemtek97s Minecraft-Mods (Minecraft **26.3**, **Fabric**) in deinem Mod-Ordner automatisch aktuell.
Du musst dir keine `.jar`-Dateien mehr schicken lassen: einmal herunterladen, und bei jedem Start holt er die neuesten Versionen.

Funktioniert mit der **Modrinth App**, der **CurseForge App**, dem offiziellen Minecraft Launcher und Prism Launcher – unter Windows 10 und 11
(es muss nichts zusätzlich installiert werden).

## Download

**[ModUpdater.exe herunterladen](https://github.com/Chemtek97/ModUpdater/releases/latest/download/ModUpdater.exe)**

Leg die Datei an einen Ort, an dem sie bleiben darf (z. B. auf den Desktop oder in einen eigenen Ordner) – nicht im Download-Ordner
herumliegen lassen, der wird gerne mal aufgeräumt.

## Erster Start

1. **Windows-SmartScreen:** Weil der ModUpdater nicht (kostenpflichtig) signiert ist, warnt Windows beim ersten Start
   („Der Computer wurde durch Windows geschützt“). Klicke auf **„Weitere Informationen“** und dann auf **„Trotzdem ausführen“**.
2. **Mod-Ordner auswählen:** Der ModUpdater zeigt dir alle Minecraft-Instanzen, die er gefunden hat (Modrinth App, CurseForge, …).
   Instanzen mit Minecraft 26.3 und Fabric stehen ganz oben (fett). Wähle die Instanz aus, mit der du spielst, und klicke auf **„Übernehmen“**.
   Ist deine Instanz nicht dabei, klicke auf **„Durchsuchen…“** und wähle den `mods`-Ordner der Instanz selbst aus.
   - Modrinth App: `%APPDATA%\ModrinthApp\profiles\<Instanzname>\mods`
   - CurseForge: `%USERPROFILE%\curseforge\minecraft\Instances\<Instanzname>\mods`
3. Danach geht es sofort los: Fehlende Mods werden installiert, alte Versionen ersetzt.

## Jeder weitere Start

Einfach `ModUpdater.exe` doppelklicken – der ModUpdater prüft sofort ohne Nachfrage alle Mods und zeigt für jede Mod an,
was passiert ist (**aktuell**, **aktualisiert von X auf Y**, **installiert** oder **Fehler**).
Wenn alles geklappt hat, schließt sich das Fenster nach 5 Sekunden von selbst. Klickst du vorher irgendwo hinein, bleibt es offen.
Bei Fehlern oder Hinweisen bleibt das Fenster immer offen, damit du lesen kannst, was los ist.

Der ModUpdater aktualisiert sich bei Bedarf auch selbst.

**Tipp:** Starte den ModUpdater einfach jedes Mal kurz, bevor du Minecraft startest.

## Mod-Ordner ändern

Klicke im Fenster auf **„Mod-Ordner ändern“**, wähle die andere Instanz aus – der neue Ordner wird gespeichert und sofort aktualisiert.

## Wichtig

- **Minecraft muss beim Aktualisieren geschlossen sein.** Läuft das Spiel noch, sind die Mod-Dateien gesperrt. Der ModUpdater meldet dann
  „Bitte Minecraft schließen und erneut starten“ und lässt die alte Datei unverändert.
- **Es werden nur die Mods aus der Liste unten angefasst.** Alle anderen Mods in deinem Ordner bleiben genau so, wie sie sind.
  Deaktivierte Mods (`*.disabled`) werden nie verändert.
- Fabric API und MaLiLib werden nur installiert, wenn sie fehlen, oder ersetzt, wenn deine Version **älter** ist. Hast du schon eine
  neuere Version, bleibt sie.
- Wenn von einer der eigenen Mods mehrere Versionen nebeneinander liegen (z. B. `guikit-1.0.2.jar` und `guikit-1.0.3.jar`),
  räumt der ModUpdater die alten automatisch weg.

### Diese Mods werden verwaltet

| Mod | Quelle |
|---|---|
| Chest Catalog | Chemtek97 |
| Color Changer | Chemtek97 |
| GuiKit | Chemtek97 |
| SEMI (Chemtek97 fork) | Chemtek97 |
| Smart Trading | Chemtek97 |
| Fabric API | Modrinth |
| MaLiLib | Modrinth |

Die Liste kommt live aus [`mods.json`](mods.json) – kommen Mods dazu, musst du nichts neu herunterladen.

## Probleme?

- **„noch keine Version veröffentlicht“** – für diese Mod gibt es noch keinen Download. Kein Fehler, einfach später nochmal starten.
- **„Zu viele Anfragen“** – GitHub erlaubt pro Internetanschluss 60 Abfragen pro Stunde. Einfach etwas später erneut starten.
- **„nicht erreichbar“** – Internetverbindung prüfen; manchmal hat auch GitHub oder Modrinth kurz Probleme.
- Einstellungen und Log-Datei liegen in `%APPDATA%\ModUpdater` (`config.json`, `log.txt`). Der Knopf **„Log öffnen“** öffnet das Log direkt.
  Wer ganz neu anfangen will, löscht `config.json` – dann kommt beim nächsten Start wieder die Ordnerauswahl.

---

## Für den Betreiber (Chemtek97)

### Wie Mod-Releases hier ankommen

Die Mod-Quellen liegen in privaten Repos. Deren CI veröffentlicht jede neue Mod-Version als Release **in diesem Repo**:

- Tag: `<modid>-<mod_version>`, z. B. `chestcatalog-1.9.9_26.3` oder `colorchanger-1.0.6`
  (`<modid>` = die `id` aus `fabric.mod.json`).
- Genau **ein** `.jar`-Asset pro Release.
- Unbedingt mit **`--latest=false`** erstellen, damit „latest release“ immer der Updater bleibt
  (sonst zeigt der Download-Link oben ins Leere):

  ```
  gh release create chestcatalog-1.9.9_26.3 build/libs/chestcatalog-1.9.9_26.3.jar --repo Chemtek97/ModUpdater --latest=false --title "Chest Catalog 1.9.9_26.3" --notes "..."
  ```

Der ModUpdater nimmt pro Mod das neueste Release (nach Veröffentlichungsdatum), dessen Tag mit `<modid>-` beginnt.
Entwürfe (Draft) und Vorabversionen (Pre-release) werden ignoriert – praktisch zum Testen.
Installiert ist eine Version, wenn im Mod-Ordner ein Jar mit dieser Mod-ID liegt, dessen `version` in `fabric.mod.json` dem Teil des Tags
nach `<modid>-` entspricht (oder dessen Dateiname und Größe exakt dem Release-Asset entsprechen). Sonst wird das Asset geladen,
Größe (und – falls GitHub sie liefert – SHA-256) und Mod-ID geprüft und **alle** Jars mit dieser Mod-ID werden durch das neue ersetzt.

### Eine Mod zu `mods.json` hinzufügen

`mods.json` wird bei jedem Start von `https://raw.githubusercontent.com/Chemtek97/ModUpdater/main/mods.json` geladen
(Änderungen sind nach wenigen Minuten aktiv, keine neue EXE nötig; ist die Datei nicht erreichbar, nimmt der Updater die eingebaute Kopie).

```json
{ "id": "meinemod", "name": "Meine Mod", "source": "github" }
{ "id": "sodium", "name": "Sodium", "source": "modrinth", "project": "sodium", "policy": "ifMissingOrOlder" }
```

| Feld | Bedeutung |
|---|---|
| `id` | Fabric-Mod-ID aus `fabric.mod.json` im Jar (Pflicht) |
| `name` | Anzeigename |
| `source` | `github` = Releases in diesem Repo (Tag `<id>-<version>`), `modrinth` = von Modrinth |
| `project` | nur Modrinth: Projekt-Slug oder -ID (Standard: `id`) |
| `policy` | nur Modrinth: `ifMissingOrOlder` (Standard; installieren wenn fehlt, ersetzen wenn älter) oder `ifMissing` (nur installieren, nie ersetzen) |

`minecraftVersion` und `loader` oben in der Datei bestimmen, welche Modrinth-Versionen gesucht werden.
Bei Modrinth wird die neueste Version vom Typ *release* genommen (nur wenn es keine gibt: *beta*, dann *alpha*);
die SHA-512/SHA-1-Prüfsumme wird geprüft.

### Neue Updater-Version veröffentlichen

1. Änderungen auf `main` pushen.
2. Tag setzen und pushen:
   ```
   git tag updater-v1.2.3
   git push origin updater-v1.2.3
   ```
3. Der Workflow [`.github/workflows/updater-release.yml`](.github/workflows/updater-release.yml) baut die EXE mit Version 1.2.3,
   führt die Offline-Tests aus und erstellt das Release `updater-v1.2.3` mit `ModUpdater.exe` als **latest**.
   Alle installierten ModUpdater laden die neue Version beim nächsten Start automatisch
   (`ModUpdater.exe.new` → laufende EXE wird zu `ModUpdater.exe.old` umbenannt → neue EXE startet; `.old` wird beim nächsten Start gelöscht).
   Liegt die EXE in einem Ordner ohne Schreibrechte, zeigt der Updater stattdessen den Download-Link an.

### Bauen und Testen

Voraussetzung: .NET SDK 8 (Ziel ist .NET Framework 4.8, das in jedem Windows 10/11 steckt; es werden keine NuGet-Pakete ausgeliefert).

```
dotnet build src\ModUpdater\ModUpdater.csproj -c Release
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1
```

`tests\run-tests.ps1` testet die EXE im Konsolen-Modus mit Test-Ordnern unter `tests\work` (eigene Mods über eine gefälschte
Releases-Liste mit selbst gebauten Jars, Fabric API / MaLiLib live von Modrinth, gesperrte Dateien, Offline, Rate-Limit, Selbst-Update).
`-SkipOnline` überspringt die Modrinth-Tests, `-SkipSelfUpdate` den Selbst-Update-Test.

### Kommandozeile

| Option | Wirkung |
|---|---|
| `--mods-dir <Ordner>` | diesen Ordner benutzen, gespeicherte Einstellung bleibt unverändert |
| `--dry-run` | nur anzeigen, was passieren würde |
| `--no-self-update` | Updater selbst nicht aktualisieren |
| `--auto-close` / `--no-auto-close` | Fenster nach erfolgreichem Lauf automatisch schließen (Standard) bzw. nie |
| `--cli` / `--console` | ohne Fenster, Ausgabe auf stdout, Exit-Code 1 bei Fehlern |
| `--list-instances` | gefundene Instanzen auflisten |

Nur für Tests: `--mods-json <Datei|URL>`, `--releases-json <Datei|URL>`, `--github-api <URL>`, `--modrinth-api <URL>`,
`--data-dir <Ordner>` (statt `%APPDATA%\ModUpdater`).

## Lizenz

[MIT](LICENSE) – Copyright (c) 2026 Chemtek97
