# ModUpdater

<img src="docs/icon-preview.png" alt="ModUpdater-Icon" width="96" align="right">

Der **ModUpdater** hält Chemtek97s Minecraft-Mods (**Fabric**) in deinem Mod-Ordner automatisch aktuell – immer passend zur Minecraft-Version deiner Instanz.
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
   Fabric-Instanzen stehen ganz oben (fett). Wähle die Instanz aus, mit der du spielst, und klicke auf **„Übernehmen“**.
   Darunter steht die **Minecraft-Version** der Instanz – sie wird automatisch erkannt. Nur wenn sie nicht stimmt, trägst du die richtige ein.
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
Im selben Fenster kannst du auch die **Minecraft-Version** korrigieren, falls sie falsch erkannt wurde (Feld „Minecraft-Version“ unter der Liste).

## Minecraft-Version

Der ModUpdater installiert nur Mod-Versionen, die zur Minecraft-Version deiner Instanz passen. Die Version erkennt er selbst:
aus den Dateien des Launchers (CurseForge `minecraftinstance.json`, Prism/MultiMC `mmc-pack.json`, ältere Modrinth App `profile.json`),
sonst aus der installierten Fabric API (z. B. `fabric-api-0.141.0+26.3.jar` → 26.3) oder – nur als Vermutung – aus den Angaben der
installierten Mods. Die Version wird zusammen mit dem Mod-Ordner gespeichert und im Fenster oben angezeigt.

Stellst du die Instanz später auf eine neue Minecraft-Version um, merkt der ModUpdater das beim nächsten Start, nimmt die neue Version
und meldet das im Fenster. Hast du die Version über **„Mod-Ordner ändern“** von Hand korrigiert, bleibt deine Korrektur, solange die
Erkennung dasselbe ergibt wie beim Speichern. Lässt sich nichts erkennen, gilt die gespeicherte Version.

Gibt es für deine Minecraft-Version (noch) keine Version einer Mod, steht dort **„keine Version für Minecraft X veröffentlicht“** –
die installierte Datei bleibt dann unverändert.

## Wichtig

- **Minecraft muss beim Aktualisieren geschlossen sein.** Läuft das Spiel noch, sind die Mod-Dateien gesperrt. Der ModUpdater meldet dann
  „Bitte Minecraft schließen und erneut starten“ und lässt die alte Datei unverändert.
- **Es werden nur die Mods aus der Liste unten angefasst.** Alle anderen Mods in deinem Ordner bleiben genau so, wie sie sind.
  Deaktivierte Mods (`*.disabled`) werden nie verändert.
- **Fabric API** wird nur installiert, wenn sie fehlt; Aktualisierung über den Launcher (neue Fabric-API-Versionen können andere Mods brechen, z. B. ExploitPreventer 1.2.1 mit Fabric API 0.168.0).
- **MaLiLib** wird nur installiert, wenn es fehlt; Aktualisierung über den Launcher (zusammen mit Litematica, MiniHUD, Tweakeroo usw.).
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

## Kompatibilitätsprüfung

Bevor der ModUpdater eine Mod installiert oder ersetzt (eigene Mods, Fabric API, MaLiLib), prüft er, ob die neue Datei zu den
anderen Mods in deinem Ordner passt – so wie Fabric beim Spielstart (`depends`/`breaks` in `fabric.mod.json`, auch die verlangte
Minecraft-Version). Würde das Spiel danach nicht mehr starten, lässt er die Datei weg und zeigt zum Beispiel:

> MaLiLib: Update auf 0.30.3 übersprungen – benötigt Litematica ≥ 0.29.2, MiniHUD ≥ 0.41.3, Tweakeroo ≥ 0.30.2 (bitte im Launcher aktualisieren)

Dann einfach die genannten Mods im Launcher aktualisieren und den ModUpdater erneut starten.

- Fehlt eine Modrinth-Mod (z. B. MaLiLib), wird die **neueste dazu passende** Version installiert – auch wenn es schon eine neuere gibt
  (z. B. MaLiLib 0.30.2 statt 0.30.3, solange noch Litematica 0.29.1 im Ordner liegt).
- Passen die Mods im Ordner schon jetzt nicht zusammen (z. B. neue MaLiLib mit alter Litematica), meldet der ModUpdater das
  (**„… passt nicht zu den installierten Mods“**), ändert aber nichts daran – er stuft nie automatisch herab.
- Andere Mods als die aus der Liste oben werden auch dabei nie verändert. Nach neueren Versionen der blockierenden Mods sucht der
  ModUpdater nicht – er nennt nur, welche Mods in welcher Version nötig sind.

## Probleme?

- **„noch keine Version veröffentlicht“** – für diese Mod gibt es noch keinen Download. Kein Fehler, einfach später nochmal starten.
- **„Zu viele Anfragen“** – GitHub erlaubt pro Internetanschluss 60 Abfragen pro Stunde. Einfach etwas später erneut starten.
- **„nicht erreichbar“** – Internetverbindung prüfen; manchmal hat auch GitHub oder Modrinth kurz Probleme.
- **„übersprungen – benötigt …“** / **„passt nicht zu den installierten Mods“** – siehe [Kompatibilitätsprüfung](#kompatibilitätsprüfung):
  die genannten Mods im Launcher aktualisieren.
- **„keine Version für Minecraft X veröffentlicht“** – für diese Minecraft-Version gibt es die Mod (noch) nicht. Stimmt die angezeigte
  Minecraft-Version nicht, über **„Mod-Ordner ändern“** korrigieren.
- Einstellungen (Mod-Ordner, Minecraft-Version) und Log-Datei liegen in `%APPDATA%\ModUpdater` (`config.json`, `log.txt`).
  Details zur Kompatibilitätsprüfung (welche Bedingung welcher Mod) stehen im Log. Der Knopf **„Log öffnen“** öffnet das Log direkt.
  Wer ganz neu anfangen will, löscht `config.json` – dann kommt beim nächsten Start wieder die Ordnerauswahl.

---

## Für den Betreiber (Chemtek97)

### Wie Mod-Releases hier ankommen

Die Mod-Quellen liegen in privaten Repos. Deren CI veröffentlicht jede neue Mod-Version als Release **in diesem Repo**:

- Tag: `<modid>-<mod_version>_<minecraft>`, z. B. `chestcatalog-1.9.9_26.3` oder `colorchanger-1.0.6_26.3`
  (`<modid>` = die `id` aus `fabric.mod.json`).
- Genau **ein** `.jar`-Asset pro Release.
- Unbedingt mit **`--latest=false`** erstellen, damit „latest release“ immer der Updater bleibt
  (sonst zeigt der Download-Link oben ins Leere):

  ```
  gh release create chestcatalog-1.9.9_26.3 build/libs/chestcatalog-1.9.9_26.3.jar --repo Chemtek97/ModUpdater --latest=false --title "Chest Catalog 1.9.9_26.3" --notes "..."
  ```

Der ModUpdater nimmt pro Mod das neueste Release (nach Veröffentlichungsdatum), dessen Tag mit `<modid>-` beginnt und dessen
Minecraft-Teil (Text nach dem **letzten** `_`) genau der Minecraft-Version der Instanz entspricht. Tags ohne `_<minecraft>`
(z. B. das alte `colorchanger-1.0.6`) werden ignoriert.
Entwürfe (Draft) und Vorabversionen (Pre-release) werden ignoriert – praktisch zum Testen.
Installiert ist eine Version, wenn im Mod-Ordner ein Jar mit dieser Mod-ID liegt, dessen `version` in `fabric.mod.json` dem Teil des Tags
nach `<modid>-` entspricht (oder dessen Dateiname und Größe exakt dem Release-Asset entsprechen). Sonst wird das Asset geladen,
Größe (und – falls GitHub sie liefert – SHA-256), Mod-ID und [Kompatibilität](#kompatibilitätsprüfung) geprüft und **alle** Jars
mit dieser Mod-ID werden durch das neue ersetzt.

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
| `source` | `github` = Releases in diesem Repo (Tag `<id>-<version>_<minecraft>`), `modrinth` = von Modrinth |
| `project` | nur Modrinth: Projekt-Slug oder -ID (Standard: `id`) |
| `policy` | nur Modrinth: `ifMissingOrOlder` (Standard; installieren wenn fehlt, ersetzen wenn älter) oder `ifMissing` (nur installieren, nie ersetzen – so steht MaLiLib in der Liste) |

Modrinth-Versionen werden für die Minecraft-Version **der Instanz** und den `loader` oben in der Datei gesucht;
`minecraftVersion` in `mods.json` ist nur noch der Standard, falls sich die Version der Instanz nicht erkennen lässt.
Bei Modrinth wird die neueste Version vom Typ *release* genommen (nur wenn es keine gibt: *beta*, dann *alpha*);
passt sie nicht zu den installierten Mods, die neueste ältere passende desselben Typs (höchstens 8 werden geprüft).
Die SHA-512/SHA-1-Prüfsumme wird geprüft.

### Neue Updater-Version veröffentlichen

1. Änderungen auf `main` pushen.
2. Tag setzen und pushen:
   ```
   git tag updater-v1.2.3
   git push origin updater-v1.2.3
   ```
3. Der Workflow [`.github/workflows/updater-release.yml`](.github/workflows/updater-release.yml) baut die EXE mit Version 1.2.3,
   führt die Offline-Tests aus und erstellt das Release `updater-v1.2.3` mit `ModUpdater.exe` als **latest**.
   Danach löscht er alle **älteren** `updater-v*`-Releases samt Tag (Mod-Releases bleiben unangetastet).
   Alle installierten ModUpdater laden die neue Version beim nächsten Start automatisch
   (`ModUpdater.exe.new` → laufende EXE wird zu `ModUpdater.exe.old` umbenannt → neue EXE startet; `.old` wird beim nächsten Start gelöscht).
   Liegt die EXE in einem Ordner ohne Schreibrechte, zeigt der Updater stattdessen den Download-Link an.

### Bauen und Testen

Voraussetzung: .NET SDK 8 (Ziel ist .NET Framework 4.8, das in jedem Windows 10/11 steckt; es werden keine NuGet-Pakete ausgeliefert).

```
dotnet build src\ModUpdater\ModUpdater.csproj -c Release
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1
```

`tests\run-tests.ps1` startet zuerst `tests\unit-tests.ps1` (Versions-Prädikate, Kompatibilitätsprüfung, Erkennung der
Minecraft-Version – lädt die EXE als Assembly) und testet dann die EXE im Konsolen-Modus mit Test-Ordnern unter `tests\work`
(eigene Mods über eine gefälschte Releases-Liste mit selbst gebauten Jars, Kompatibilität mit einer gefälschten Modrinth-API,
Minecraft-Version und `config.json`, Fabric API / MaLiLib live von Modrinth – inkl. des Litematica-0.29.1-Falls mit echten Jars –,
gesperrte Dateien, Offline, Rate-Limit, Selbst-Update).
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
`--data-dir <Ordner>` (statt `%APPDATA%\ModUpdater`), `--mc <Version>` (Minecraft-Version fest vorgeben, nichts speichern).

## Lizenz

[MIT](LICENSE) – Copyright (c) 2026 Chemtek97
