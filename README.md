<p align="center"><img src="logo.png" width="140" alt="NVIDIA MANAGER"></p>

<h1 align="center">NVIDIA MANAGER</h1>

<p align="center">Reflex 2 (Frame Warp), DLSS 5 y Multi Frame Generation para tus juegos de PC, desde una sola app.</p>

> Proyecto de la comunidad. **No tiene relación con NVIDIA Corporation.** NVIDIA, DLSS y Reflex son marcas de NVIDIA.

## Descargar

Baja **`NVIDIA-MANAGER-Setup.exe`** de la [última versión](../../releases/latest) y ábrelo:

- Se instala en tu usuario (no pide administrador).
- Crea el acceso directo en el escritorio y en el menú Inicio.
- Aparece en *Aplicaciones instaladas* de Windows para desinstalarlo (y al desinstalar te deja quitar los mods de tus juegos).
- Se actualiza sola desde aquí. Cada versión se comprueba con SHA-256.

## Qué hace

- **Juegos**: los detecta solos (Steam, Epic, GOG, Ubisoft, EA, Xbox y carpetas de juegos). También puedes añadir un `.exe` o una carpeta con varios juegos. Las portadas se ponen solas desde Steam, o desde SteamGridDB si pones tu clave.
- **Jugar**: cada portada tiene su botón ▶. El launcher se minimiza y, si quieres, vuelve a aparecer cuando cierras el juego.
- **Tecnologías**, una por juego, con todo configurable:
  - **Reflex 2 · Frame Warp**: complemento de ReShade de [chasmlol/reflex2-framewarp-reshade](https://github.com/chasmlol/reflex2-framewarp-reshade). Necesita `nvngx_latewarp.dll` de tu copia de THE FINALS.
  - **DLSS 5 · Neural Rendering**: ReShade + RenoDX DLSS 5, con los archivos que ya tienes en tu PC.
  - **Multi Frame Generation**: perfil del driver NVIDIA (hasta 6x, Smooth Motion…). No toca los archivos del juego.
- **Quitar archivos**: deja cada juego exactamente como estaba (se guardan copias de lo que se cambia).
- **Personalizar**: color de la app, icono del escritorio y fondo propio (foto o vídeo MP4). Cada uno lo suyo.
- **Administrador**: quien tiene permiso de escritura en este repositorio puede añadir tecnologías nuevas para todos desde la app. Se publican en `catalogo.json` y en la versión `archivos`.

⚠ **No uses mods de ReShade en juegos online ni en juegos con antitrampas: te pueden banear.**

## Qué no lleva

NVIDIA MANAGER **no reparte** ReShade ni archivos de NVIDIA. Lo que se descarga viene de las versiones oficiales en GitHub de cada proyecto y se comprueba con SHA-256. ReShade se baja de [reshade.me](https://reshade.me) («with full add-on support»).

## Compilar

Solo hace falta Windows con .NET Framework 4: ejecuta `compilar.bat`. Deja `salida\NvidiaManager.exe` y `salida\NVIDIA-MANAGER-Setup.exe`.
