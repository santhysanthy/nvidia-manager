# Graph Report - nvidia-manager  (2026-12-20)

## Corpus Check
- 12 files · ~44,735 words
- Verdict: corpus is large enough that graph structure adds value.
- Unclassified: 3 file(s) not represented in the graph (top: (none) 1, .bat 1, .ico 1)

## Summary
- 529 nodes · 1835 edges · 14 communities (9 shown, 5 thin omitted)
- Extraction: 97% EXTRACTED · 3% INFERRED · 0% AMBIGUOUS · INFERRED: 48 edges (avg confidence: 0.85)
- Token cost: 0 input · 0 output

## Graph Freshness
- Built from commit: `735b30a2`
- Run `git rev-parse HEAD` and compare to check if the graph is stale.
- Run `graphify update .` after code changes (no API cost).

## Community Hubs (Navigation)
- Principal
- Graphics
- App.Log
- Tec
- Setup
- Juego
- Drs
- Motor.cs
- EditorTec
- Sonido
- Principal.Fondo
- Locales
- Detector
- README.md

## God Nodes (most connected - your core abstractions)
1. `Principal` - 126 edges
2. `Setup` - 44 edges
3. `Juego` - 43 edges
4. `Tec` - 35 edges
5. `Ui` - 27 edges
6. `EditorTec` - 26 edges
7. `Drs` - 25 edges
8. `Escritorio` - 23 edges
9. `Sonido` - 21 edges
10. `IFileDialog` - 19 edges

## Surprising Connections (you probably didn't know these)
- `FaltaArchivo` --references--> `Archivo`  [EXTRACTED]
  Motor.cs → Datos.cs
- `EditorTec` --references--> `Tec`  [EXTRACTED]
  Editor.cs → Datos.cs
- `Principal` --references--> `Juego`  [EXTRACTED]
  Principal.cs → Datos.cs
- `Principal` --references--> `VideoFondo`  [EXTRACTED]
  Principal.cs → FondoPropio.cs
- `Principal` --references--> `AF`  [EXTRACTED]
  Principal.cs → Ui.cs

## Import Cycles
- None detected.

## Communities (14 total, 5 thin omitted)

### Community 0 - "Principal"
Cohesion: 0.07
Nodes (5): Principal, CreateParams, Toast, Trabajo, Zona

### Community 2 - "App.Log"
Cohesion: 0.05
Nodes (11): Escritorio, Acceso, Carpeta, ExeInstalado, FileOpenDialogCo, IFileDialog, IShellItem, RutaDef (+3 more)

### Community 3 - "Tec"
Cohesion: 0.09
Nodes (13): App, Descargas, MisArchivos, Portadas, Catalogo, RutaCache, RutaMias, DeSerie (+5 more)

### Community 4 - "Setup"
Cohesion: 0.07
Nodes (9): Setup, AccesoEscritorio, AccesoInicio, Carpeta, CreateParams, Exe, RBoton, RCerrar (+1 more)

### Community 5 - "Juego"
Cohesion: 0.09
Nodes (12): Datos, Ruta, EstadoMod, Juego, AlgoActivo, Carpeta, TieneArchivos, Opcion (+4 more)

### Community 6 - "Drs"
Cohesion: 0.11
Nodes (14): Drs, F0, FCreateApp, FCreateProf, FDel, FDelProf, FFindApp, FFindProf (+6 more)

### Community 9 - "Sonido"
Cohesion: 0.26
Nodes (3): Sonido, Pista, N

### Community 10 - "Principal.Fondo"
Cohesion: 0.13
Nodes (4): FondoPropio, Oscuro, Ruta, VideoFondo

### Community 13 - "README.md"
Cohesion: 0.40
Nodes (4): Compilar, Descargar, Qué hace, Qué no lleva

## Knowledge Gaps
- **21 isolated node(s):** `Carpeta`, `AlgoActivo`, `TieneArchivos`, `Ruta`, `RutaMias` (+16 more)
  These have ≤1 connection - possible missing edges or undocumented components. (Counts symbols only; 84 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **5 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `Principal` connect `Principal` to `Graphics`, `App.Log`, `Tec`, `Setup`, `Juego`, `Motor.cs`, `EditorTec`, `Principal.Fondo`?**
  _High betweenness centrality (0.320) - this node is a cross-community bridge._
- **Are the 2 inferred relationships involving `Tec` (e.g. with `EditorTec.EditorTec()` and `Instalador.QuitarTodo()`) actually correct?**
  _`Tec` has 2 INFERRED edges - model-reasoned connections that need verification._
- **What connects `Carpeta`, `AlgoActivo`, `TieneArchivos` to the rest of the system?**
  _21 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Principal` be split into smaller, more focused modules?**
  _Cohesion score 0.07283702213279677 - nodes in this community are weakly interconnected._
- **Why does `Setup` connect `Setup` to `Graphics`, `App.Log`, `Motor.cs`, `EditorTec`?**
  _High betweenness centrality (0.103) - this node is a cross-community bridge._
- **Should `App.Log` be split into smaller, more focused modules?**
  _Cohesion score 0.053613053613053616 - nodes in this community are weakly interconnected._
- **Why does `Escritorio` connect `App.Log` to `Graphics`, `Motor.cs`, `EditorTec`?**
  _High betweenness centrality (0.079) - this node is a cross-community bridge._