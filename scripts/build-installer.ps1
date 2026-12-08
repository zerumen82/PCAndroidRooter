param(
    [string] $IsccPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectFile = Join-Path $projectRoot 'PCAndroidRooter\PCAndroidRooter.csproj'
[xml] $project = Get-Content -LiteralPath $projectFile -Raw
$version = [string] $project.Project.PropertyGroup.Version
if ([string]::IsNullOrWhiteSpace($version)) {
    throw 'Falta Version en PCAndroidRooter.csproj.'
}

if ([string]::IsNullOrWhiteSpace($IsccPath)) {
    $compiler = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($compiler) {
        $IsccPath = $compiler.Source
    } else {
        $IsccPath = Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'
    }
}
if (-not (Test-Path -LiteralPath $IsccPath -PathType Leaf)) {
    throw "No se encuentra ISCC.exe: $IsccPath"
}

$publishDir = Join-Path $projectRoot "out_exe\publish_v$version"
& dotnet publish $projectFile -c Release -r win-x64 --self-contained -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'Falló dotnet publish.' }

$installerScript = Join-Path $projectRoot 'installer\PCAndroidRooter.iss'
& $IsccPath "/DAppVersion=$version" $installerScript
if ($LASTEXITCODE -ne 0) { throw 'Falló Inno Setup Compiler.' }

$result = Join-Path $projectRoot "out_exe\installer\PCAndroidRooter_Setup_v$version.exe"
if (-not (Test-Path -LiteralPath $result -PathType Leaf)) {
    throw "No se generó el instalador: $result"
}
Write-Output $result
