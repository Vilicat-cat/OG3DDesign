# OG3DDesign

A cross-platform tool for agricultural field leveling design in **OpenGrade3D**, built with **.NET 8** and **Avalonia UI** (MVVM architecture).

> **Note:** Active development project. Always verify topographic and leveling calculations before field application.

---

## Key Features

* **Data Import & Localization:** Imports and merges OpenGrade3D field folders, classifies survey codes, removes duplicates, and computes boundaries and least-squares drainage with a bilingual EN/ES interface.
* **Interactive Map & Editing Tools:** Offers Survey, Proposed, and Cut/Fill map views with zoom/pan controls, boundary polygon creation, area-based point deletion with **Undo** (`Ctrl+Z`), and cross-section profile inspection.
* **Leveling Solver & Design Zones:** Includes 3 solver modes (*Free*, *Fixed direction*, *Direction + slope*), interactive slope vector drawing, target cut/fill ratio adjustment, and multi-zone design support.

---

## Installation and Usage

### Option 1: Download Compiled Version
1. Download the package from the **[Releases](https://github.com)** page.
2. Extract the `.zip` archive and run `OG3DDesign.exe` (or the Linux/macOS executable).
3. Click **Open field folder…** to select an `OG3d_*` survey folder.

### Option 2: Build from Source
* **Visual Studio (Windows):** Open `OG3DDesign.sln` (.NET 8 SDK), set `OG3DDesign.App` as startup, and build or run the project.
* **Command Line:** Run `dotnet build OG3DDesign.App/OG3DDesign.App.csproj` followed by `dotnet run --project OG3DDesign.App/OG3DDesign.App.csproj`.

---

## License

Released under the **GNU General Public License v3.0 (GPL-3.0)**. See the [LICENSE](LICENSE) file for details.
