<div align="center">
  <img src="AssetsManager/Resources/Img/logo.png" alt="AssetsManager logo" width="104">
</div>

# 🛠️ AssetsManager

[![Latest Release](https://img.shields.io/github/v/release/Neinndall/AssetsManager?color=yellow&logo=github&logoColor=white&label=Release&style=flat)](https://github.com/Neinndall/AssetsManager/releases)
[![Downloads](https://img.shields.io/github/downloads/Neinndall/AssetsManager/total?color=blue&logo=github&logoColor=white&label=Downloads&style=flat)](https://github.com/Neinndall/AssetsManager/releases)
[![License](https://img.shields.io/github/license/Neinndall/AssetsManager)](LICENSE)

AssetsManager is a modern desktop suite built with **Avalonia UI 11.2.5** and **.NET 10** designed for League of Legends enthusiasts who need to analyze, manage, and track changes to game assets across **PBE** and **LIVE** updates. It brings WAD archive comparison, deep asset exploration, 3D model and VFX visualization, hash research, Riot News, and real-time monitoring together in one Luxury Obsidian IDE workspace.

## 🚀 Getting Started

### Requirements

- **Windows x64**.
- **.NET 10 Desktop Runtime** for framework-dependent builds.
- **Microsoft Edge WebView2 Runtime** for embedded audio waveforms, video previews, and web content.
- A local **League of Legends installation** (LIVE and/or PBE) or extracted assets for workflows that inspect game files.

### Installation and first launch

1. Download a build from the [Releases page](https://github.com/Neinndall/AssetsManager/releases).
2. Extract the complete archive and launch `AssetsManager.exe` from the extracted folder.
3. Open **Settings** (`Ctrl+,`) and configure your **LIVE** / **PBE** installation paths and output folders. The **Home** dashboard immediately shows whether each configured path is **READY**, **MISSING**, or requires **SETUP**.
4. Use the integrated **Update Manager** under **Help → Updates** to stay current with application releases and hash dictionaries.

Settings are persisted in `config.json`, including update channels, background surveillance intervals, export preferences, favorites, and notification rules.

## 🏛️ Main Workspaces

### 🏠 Home

The starting point for checking your environment setup and launching core modules or standalone utilities.

- **Path Readiness:** Live status badges (**READY**, **SETUP**, **MISSING**) for your PBE, LIVE, and local asset directories.
- **Quick Tools:** Launch **Universal Converter**, **Audio Player**, and **Quick Notepad** directly without leaving your session.
- **Workspace Access:** Jump straight into **Asset Explorer** (`PBE`, `LIVE`, or `LOCAL`), **WAD Comparator**, **3D Studio**, **Hash Guessing Lab**, **News Center**, and **Monitor Suite**.

### 🔄 Comparator

Compare game installations, backups, or individual WAD files and inspect every change inside their archives.

- **Analysis Context:** Switch cleanly between **Directory** (full installation diff) and **WAD File** (single archive diff) with Quick Pick selectors and **Smart Sync** for matching Base/Target paths.
- **WAD Comparison:** Use archive checksums to detect **New**, **Modified**, **Removed**, and **Renamed** assets, including entire WAD containers.
- **Diagnostic Overview:** Review asset distribution and payload metrics, then inspect changes through hierarchical trees and visual previews.
- **Asset Differences:** Compare text, JSON, Ritobin-formatted `.bin`, textures (Side-by-Side, Slider, Onion Skin, and animated GIF/MP4 Timeline export), audio banks, and 3D `.skn` meshes.
- **Export Results:** Extract raw original files (**Extract**) or save converted assets (**Save Smart**) with per-file status and direct access to output folders.
- **Comparison History:** Reopen archived comparisons from **Monitor → History** and inspect backed-up chunks offline.

### 📂 Explorer

Browse League of Legends WAD archives and extracted directories with a fast, PakForge-inspired navigation and preview interface.

- **Source Modes:** Switch seamlessly between **PBE**, **LIVE**, **LOCAL**, and archived **RESULTS** views.
- **Color-Coded Asset Tree & Grid:** Visually distinct icons and accent colors for folders, `.wad.client` containers, textures, audio banks/events, videos, data files, and 3D models, plus an asynchronous thumbnail **Grid View**.
- **Collapsible Favorites:** Pin frequently visited paths per client (`PBE` / `LIVE` / `LOCAL`) for one-click navigation across sessions.
- **IDE Pinned Tabs & Dual View:** Open temporary previews (italic) or pin multiple assets (bold) side by side, close tabs with middle-click, and inspect paired content/image previews in **Dual View**.
- **Search & Go To:** Filter archives in real time with match highlighting or jump directly to any logical path.
- **Rich Previews & Narrative Metadata:** Inspect `.dds`/`.tex` textures with Riot catalog metadata, formatted `.bin`/`.troybin`/`.stringtable`/`.luabin64`/JSON/JS/CSS via AvaloniaEdit, `.webm`/`.mp4` video, and Wwise `.wem`/`.bnk`/`.wpk` audio with **WaveSurfer.js** waveforms.
- **Audio Bank Inspection:** Expand `.bnk` and `.wpk` packages into event and HIRC container hierarchies with automatic dependency linking.
- **Context Actions:** Export **Smart** (converted) or **RAW** (original bytes) preserving WAD hierarchy, send textures to **Image Merger**, or add assets directly to **Asset Watcher**.

### 🎮 3D Studio (Viewer)

Inspect character models, animations, chromas, maps, and particle systems through **Model Viewer** and **VFX Studio**.

#### Model Viewer

- **Load Project:** Load character `.skn`/`.skl` meshes with textures, toggle submeshes, and play `.anm` animations.
- **Chroma Library:** Browse skin and chroma variants and compare their models and textures.
- **Model Arrangement:** Place multiple actors, multi-select with **Ctrl+Click** or **Shift+Click**, and position selections with the XYZ transform gizmo.
- **Viewport Display & Export:** Configure ground, grid, sky, and antialiasing, and capture transparent UHD PNG snapshots.

#### VFX Studio

Load an extracted project folder to inspect BIN data, character assets, particle systems, and `.mapgeo` maps with their dependencies.

- **Project Tree:** Browse map geometry, materials, chunks, characters, and particle definitions.
- **Character & Emitter Inspector:** Play animations with attached particle effects, inspect emitters, filter timeline rows, and toggle visibility or solo states.
- **Timeline & T-Pose:** Play, pause, seek, adjust playback speed, loop previews (enabled by default), and toggle bind pose from the viewport toolbar.
- **Map Environment & Shaders:** Preview map variants, elemental rifts, structures, lighting, and optional **Map VFX Effects** / **Game Shaders** powered by the DXBC → SPIR-V → GLSL translation pipeline.

#### Viewport Navigation

| Control | Action |
| --- | --- |
| **Left mouse drag** | Look around from the camera position in perspective mode |
| **Alt + left mouse drag** | Orbit around the camera target |
| **W / A / S / D** | Move through the scene |
| **Shift** while moving | Move faster |
| **Ctrl** while moving | Move slower |
| **Mouse wheel** | Zoom |

### 🔬 Hash Lab

Research unresolved asset paths and identifiers using game content and persistent local inventories.

- **Research Domains:** Inspect unresolved **GAME**, **LCU**, and **BIN / RST** hashes.
- **WAD and BIN Search:** Scan archive content and BIN properties for candidate paths, textures, and identifiers.
- **Candidate Validation & Persistence:** Verify discoveries against hashes before accepting matches and preserve progress across patches.

### 📰 News

Browse official Riot articles, patch notes, and videos inside the application.

- **Categories & Search:** Filter news by category and search article or video content.
- **Inline Reader & Alerts:** Read articles with embedded media and receive notifications when new posts are published.

### 📡 Monitor

Track PBE availability, local asset changes, historical comparisons, RMAN versions, backups, and Riot API data in one unified workspace.

| Tab | What it does |
| --- | --- |
| **Dashboard** | Live 4+2 bento telemetry for PBE Server, Core build, Hash Database, System health, Asset Watcher, and Asset Tracker |
| **Watcher** | Monitor local game files and plugins with baseline hashing, change history, and instant diffs |
| **History** | Browse and reopen archived **WAD Comparisons**, **Watcher History**, and **Saved Diffs** directly via *View Diff* |
| **Tracker** | Probe and track sequential Riot CDN assets in a 4-column card grid with batch scanning and download |
| **Versions** | Discover regional versions, filter RMAN manifests, pick download locales (`es_ES`, `es_MX`, `en_US`, `tr_TR`), and install Client or Game builds |
| **Backups** | Create, manage, and clean local installation snapshots and their chunk dependencies |
| **API Center** | Connect to LCU and inspect **Sales Catalog**, **Mythic Shop**, **Event Passes**, and **CDN Catalog** with one-click **Export PNG** |

## 🧰 Utilities

- **Universal Converter:** Batch convert textures (`.tex`, `.dds`, `.png`, `.webp`, `.jpg`) and audio (`.wem`, `.ogg`, `.wav`, `.flac`, `.mp3`).
- **Audio Player:** Standalone WaveSurfer.js deck with playlists, saved packs, and `.wem`/`.ogg`/`.wav`/`.mp3`/`.flac` playback.
- **Image Merger:** Combine selected textures into customizable multi-column PNG contact sheets.
- **Quick Notepad:** Scratchpad with syntax highlighting for quick notes and JSON/BIN snippets.

## 💾 Files and Output

Application configuration, hash dictionaries, caches, and backups are stored under `%LOCALAPPDATA%\AssetsManager\` (alongside your configured export folders):

| Folder | Contains |
| --- | --- |
| `hashes\` | Synchronized CommunityDragon GAME, LCU, BIN, and RST hash dictionaries |
| `hash_lab\` | Persistent unresolved hash inventories and guessing discoveries |
| `api_cache\` | Cached Riot API responses (Sales, Mythic Shop, Event Passes) |
| `versions\` | Downloaded RMAN manifest lists for League Client and Game Client |
| `AssetsDownloaded\` | Default output folder for extracted and smart-converted assets |

## ⌨️ Keyboard Shortcuts

| Shortcut | Action |
| --- | --- |
| **Ctrl + 1–7** | Switch between Home, Comparator, Explorer, 3D Studio, Hash Lab, News, and Monitor |
| **Ctrl + B** | Collapse or expand the navigation sidebar |
| **Ctrl + L** | Expand or minimize the bottom Output Console |
| **Ctrl + ,** | Open Settings |
| **Esc** | Cancel the currently running background operation |

## 🤝 Contributing

Open an issue using the [issue templates](.github/ISSUE_TEMPLATE), or submit a pull request with a clear description of the change and relevant validation. Consult [CHANGELOG.md](CHANGELOG.md) for the full release history.

## 📄 License

AssetsManager is licensed under the [GNU General Public License v3.0](LICENSE). Bundled dependencies retain their respective licenses.
