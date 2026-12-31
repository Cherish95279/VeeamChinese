$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$srcDir      = Join-Path $projectRoot 'src'
$dictDir     = Join-Path $projectRoot 'dictionary'
$distDir     = Join-Path $projectRoot 'dist'
$tempDir     = Join-Path $env:TEMP ("VeeamChineseBuild_" + [Guid]::NewGuid().ToString('N'))
$stagingDir  = Join-Path $tempDir 'dist'
$backupDir   = Join-Path $tempDir 'previous-dist'
$reviewed    = Join-Path $dictDir 'reviewed-translations.json'
$reviewedBackup = Join-Path $tempDir 'reviewed-translations.json'
$buildSucceeded = $false

# The installer remains a .NET Framework 4.x WinForms executable.
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$publishFiles = @('ChineseHook.dll', 'Veeam原生汉化安装器.exe')

try {
    if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
        throw "找不到安装器所需的 C# 编译器：$csc"
    }

    $dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) {
        throw '找不到 dotnet SDK。构建 .NET 10 Startup Hook 需要安装 .NET 10 SDK。'
    }

    $sdkLines = @(& dotnet --list-sdks)
    if ($LASTEXITCODE -ne 0 -or -not ($sdkLines | Where-Object { $_ -match '^10\.' })) {
        throw '未检测到 .NET 10 SDK。请先安装 .NET 10 SDK；仅有运行时不足以构建 Startup Hook。'
    }

    [void][IO.Directory]::CreateDirectory($stagingDir)
    [void][IO.Directory]::CreateDirectory($backupDir)

    # Keep the generated reviewed dictionary recoverable if any later build step fails.
    if (Test-Path -LiteralPath $reviewed -PathType Leaf) {
        Copy-Item -LiteralPath $reviewed -Destination $reviewedBackup
    }

    $tsvPath = Join-Path $tempDir 'translations.tsv'
    & python (Join-Path $dictDir 'finalize_dictionary.py') $tsvPath
    if ($LASTEXITCODE -ne 0) { throw 'Dictionary generation or placeholder validation failed.' }

    # Compile the Startup Hook against the same .NET 10 Windows Desktop framework
    # used by the Veeam 13.2 processes. Do not compile this DLL with .NET Framework csc.
    $hookProject = Join-Path $tempDir 'ChineseHook.csproj'
    $escapedHook = [System.Security.SecurityElement]::Escape((Join-Path $srcDir 'ChineseHook.cs'))
    $escapedWpf = [System.Security.SecurityElement]::Escape((Join-Path $srcDir 'WpfTranslation.cs'))
    $escapedSchedule = [System.Security.SecurityElement]::Escape((Join-Path $srcDir 'ScheduleComboTranslation.cs'))
    $escapedTsv = [System.Security.SecurityElement]::Escape($tsvPath)

    $projectXml = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <UseWPF>true</UseWPF>
    <EnableWindowsTargeting>true</EnableWindowsTargeting>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <Nullable>disable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <OutputType>Library</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$escapedHook" />
    <Compile Include="$escapedWpf" />
    <Compile Include="$escapedSchedule" />
    <EmbeddedResource Include="$escapedTsv" LogicalName="Translations" />
  </ItemGroup>
</Project>
"@
    Set-Content -LiteralPath $hookProject -Value $projectXml -Encoding UTF8

    & dotnet build $hookProject --configuration Release --output $stagingDir --nologo
    if ($LASTEXITCODE -ne 0) { throw 'ChineseHook.dll .NET 10 compilation failed.' }

    $hookOut = Join-Path $stagingDir 'ChineseHook.dll'
    if (-not (Test-Path -LiteralPath $hookOut -PathType Leaf)) {
        throw 'The .NET 10 build did not produce ChineseHook.dll.'
    }

    # The installer is a separate utility; retain its existing .NET Framework target.
    # Embed the Hook so releasing the EXE alone is sufficient for installation.
    $installerOut = Join-Path $stagingDir 'Veeam原生汉化安装器.exe'
    & $csc /nologo /target:winexe /platform:x64 `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Web.Extensions.dll /r:System.Core.dll `
        "/win32manifest:$(Join-Path $srcDir 'app.manifest')" `
        "/resource:$hookOut,VeeamChinese.ChineseHook.dll" `
        "/out:$installerOut" `
        (Join-Path $srcDir 'NativeInstaller.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Veeam原生汉化安装器.exe compilation failed.' }

    $installerAssembly = [Reflection.Assembly]::LoadFile($installerOut)
    $embeddedHook = $installerAssembly.GetManifestResourceStream('VeeamChinese.ChineseHook.dll')
    if ($null -eq $embeddedHook) {
        throw 'The installer does not contain the embedded ChineseHook.dll resource.'
    }
    try {
        if ($embeddedHook.Length -ne (Get-Item -LiteralPath $hookOut).Length) {
            throw 'The embedded ChineseHook.dll resource has an unexpected size.'
        }
    }
    finally {
        $embeddedHook.Dispose()
    }

    foreach ($name in $publishFiles) {
        $staged = Join-Path $stagingDir $name
        if (-not (Test-Path -LiteralPath $staged -PathType Leaf)) {
            throw "构建产物不存在：$staged"
        }
        if ((Get-Item -LiteralPath $staged).Length -le 0) {
            throw "构建产物为空：$staged"
        }
    }

    # Save current published binaries, then publish both staged files as a pair.
    foreach ($name in $publishFiles) {
        $current = Join-Path $distDir $name
        if (Test-Path -LiteralPath $current -PathType Leaf) {
            Copy-Item -LiteralPath $current -Destination (Join-Path $backupDir $name)
        }
    }

    [void][IO.Directory]::CreateDirectory($distDir)
    try {
        foreach ($name in $publishFiles) {
            Copy-Item -LiteralPath (Join-Path $stagingDir $name) `
                -Destination (Join-Path $distDir $name) -Force
        }
    }
    catch {
        foreach ($name in $publishFiles) {
            $current = Join-Path $distDir $name
            $previous = Join-Path $backupDir $name
            if (Test-Path -LiteralPath $previous -PathType Leaf) {
                Copy-Item -LiteralPath $previous -Destination $current -Force
            }
            elseif (Test-Path -LiteralPath $current -PathType Leaf) {
                Remove-Item -LiteralPath $current -Force
            }
        }
        throw
    }

    $buildSucceeded = $true
    Write-Output "Build complete: $distDir"
    Write-Output 'Installer payload: standalone EXE with embedded ChineseHook.dll'
    Write-Output 'ChineseHook target: .NET 10 Windows Desktop (net10.0-windows)'
    Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $distDir 'ChineseHook.dll')
    Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $distDir 'Veeam原生汉化安装器.exe')
}
finally {
    if (-not $buildSucceeded -and (Test-Path -LiteralPath $reviewedBackup -PathType Leaf)) {
        Copy-Item -LiteralPath $reviewedBackup -Destination $reviewed -Force
    }
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
