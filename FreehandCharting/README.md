# Freehand Charting

Build the sibling FreehandChartingAssets project in Unity 2019.1.10f1 using
Assets > Build AssetBundles. Then build FreehandCharting.csproj in Visual Studio,
or run `dotnet build FreehandCharting.csproj -c Release`.

The C# project reads the bundle directly from
../FreehandChartingAssets/AssetBundles/freehandcharting.assets and places it beside
FreehandCharting.dll in bin/Debug or bin/Release. Both files are automatically copied
to Sailwind/BepInEx/plugins/FreehandCharting. No bundle is kept in this source folder.

Set GameFolder to override the Sailwind installation directory.
Set DeployMod=false to build without installing, or InstallFolder to override
the deployment destination. Clean removes the two installed mod files.
