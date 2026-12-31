param(
    [string]$VeeamRoot = 'C:\Program Files\Veeam\Endpoint Backup'
)

$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testRoot = Join-Path $env:TEMP ('VeeamChineseInstallerSafetyBuild_' + [Guid]::NewGuid().ToString('N'))
$testExe = Join-Path $testRoot 'InstallerSafetyRegression.exe'
$hookPath = Join-Path $projectRoot 'dist\ChineseHook.dll'

if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    throw "找不到 .NET Framework C# 编译器：$csc"
}
if (-not (Test-Path -LiteralPath $VeeamRoot -PathType Container)) {
    throw "找不到 Veeam 安装目录：$VeeamRoot"
}
if (-not (Test-Path -LiteralPath $hookPath -PathType Leaf)) {
    throw "找不到 Hook 构建产物：$hookPath"
}

try {
    [void][IO.Directory]::CreateDirectory($testRoot)

    $arguments = @(
        '/nologo'
        '/target:exe'
        '/platform:x64'
        '/main:InstallerSafetyRegression'
        '/r:System.Windows.Forms.dll'
        '/r:System.Drawing.dll'
        '/r:System.Xml.dll'
        '/r:System.Web.Extensions.dll'
        '/r:System.Core.dll'
        "/resource:$hookPath,VeeamChinese.ChineseHook.dll"
        "/out:$testExe"
        (Join-Path $projectRoot 'src\NativeInstaller.cs')
        (Join-Path $projectRoot 'tests\InstallerSafetyRegression.cs')
    )

    & $csc @arguments
    if ($LASTEXITCODE -ne 0) {
        throw 'Installer safety regression compilation failed.'
    }

    & $testExe $VeeamRoot
    if ($LASTEXITCODE -ne 0) {
        throw 'Installer safety regression failed.'
    }
}
finally {
    if (Test-Path -LiteralPath $testRoot) {
        $resolvedTemp = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
        $resolvedTest = [IO.Path]::GetFullPath($testRoot).TrimEnd('\') + '\'
        if ($resolvedTest.StartsWith($resolvedTemp, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
