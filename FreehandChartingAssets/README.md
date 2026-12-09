# Freehand Charting assets

Open this project in Unity 2019.1.10f1 and use Assets > Build AssetBundles.
Keep Player > Other Settings > Color Space set to Linear, matching Sailwind.
Gamma-built material shaders render incorrectly in the game's Linear renderer.
The Windows 64-bit bundle is written to AssetBundles/freehandcharting.assets.
The sibling FreehandCharting C# project copies it directly during its build.

Keep the built-in AssetBundle module enabled in Packages/manifest.json.
Models, textures, fonts and the Editor build command are in Assets.
Assign assets or a content folder to freehandcharting.assets using the AssetBundle
field at the bottom of Unity's Inspector. Assets within an assigned folder inherit
its bundle assignment unless explicitly assigned to another bundle.
Unity detects asset types automatically. Import settings are saved in .meta files.
The build command uses these editor assignments without a file list, aliases or
import-setting overrides. Assets/Editor and the .asmdef should stay unassigned.
The lettering pen uses a continuous 256x512 Pen.png unwrap for wood and brass,
with the original bands and an ink-darkened nib.
PenFinish.mat and ClothFinish.mat are saved materials assigned to the FBX models.
Cloth.png is a finished 64x192 texture baked offline from vanilla sailcloth and
our existing ink stains. Both tools use their saved materials directly at runtime.

Commit Assets with its .meta files, Packages and ProjectSettings.
The .gitignore is based on .collabignore with added Git exclusions for generated
Unity caches and build outputs. Unity recreates those files on import.

