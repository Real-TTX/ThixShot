# ThixShot – Logo

Ein aufgenommenes Bild (Landschaft mit Sonne) in den weißen Eckmarken einer Bildschirmauswahl, auf einer Kachel –
im Stil aller Thix-Apps (Kachel mit Rand, weißer Gegenstand, Akzent in der Farbe der App). Hauptfarbe **#0891B2**,
Kachel und Abstufungen nach dem Icon-System (Matthix.Apps `docs/ICONS.md`). UI-Akzent **#0F748F** (weißer Text darauf ≥ 4,5 : 1), Akzenttext auf Hell **#0E819E**.

| Datei | Detailstufe | Einsatz |
|---|---|---|
| `logo-icon.svg` | voll (ab 48 px): Bild mit Sonne und zwei Bergen, vier Eckmarken | App-Icon (Windows .ico ab 48 px, macOS .icns), Fenster, Titelleiste |
| `logo-small.svg` | reduziert (16–32 px): ein weißes Bild mit einem Berg, dicke Eckmarken, Kachel randlos | kleine .ico-Größen, Taskleiste |
| `logo-full.svg` | Icon + Wortmarke „Thix**Shot**“ | README, Kopfzeilen |

`png/` enthält alle gerenderten Größen. Neu erzeugen (nach jeder Änderung an einer SVG):

```
cd tools && npm install && node render-icons.js
```

Das Skript rendert mit Playwrights Headless-Shell (nie Edge oder Chrome unter Windows) und schreibt zusätzlich `src/ThixShot/Assets/ThixShot.ico`
(Programm, Fenster, MSI), `ThixShot.png` (1024 px mit Apples Rand; `scripts/package-macos.sh` baut daraus das `.icns`) und
`Mark.png` (Logo in den Titelleisten und der Bereitschaftsleiste).
Das Icon liegt außerdem im ThixLauncher (`src/ThixLauncher/Assets/apps/thixshot.png` = `png/thixshot-256.png`).
