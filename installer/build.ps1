# Builds the installer: publishes the app self-contained (so the target PC needs no .NET) and compiles the Inno Setup script.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Remove-Item "$here\payload" -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish "$here\..\FolderTiles.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$here\payload"
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "$here\FolderTiles.iss"
