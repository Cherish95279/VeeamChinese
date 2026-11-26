$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$srcDir      = Join-Path $projectRoot 'src'
$dictDir     = Join-Path $projectRoot 'dictionary'
$distDir     = Join-Path $projectRoot 'dist'
$tempDir     = Join-Path $env:TEMP ("VeeamChineseBuild_" + [Guid]::NewGuid().ToString('N'))

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'

try {
    [void][IO.Directory]::CreateDirectory($distDir)
    [void][IO.Directory]::CreateDirectory($tempDir)

    $tsvPath = Join-Path $tempDir 'translations.tsv'
    & python (Join-Path $dictDir 'finalize_dictionary.py') $tsvPath
    if ($LASTEXITCODE -ne 0) { throw 'Dictionary generation or placeholder validation failed.' }

    $hookOut = Join-Path $distDir 'ChineseHook.dll'
    & $csc /nologo /target:library `
        /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        "/r:$wpf\WindowsBase.dll" "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" `
        "/out:$hookOut" `
        "/resource:$tsvPath,Translations" `
        (Join-Path $srcDir 'ChineseHook.cs') `
        (Join-Path $srcDir 'WpfTranslation.cs') `
        (Join-Path $srcDir 'ScheduleComboTranslation.cs')
    if ($LASTEXITCODE -ne 0) { throw 'ChineseHook.dll compilation failed.' }

    $installerOut = Join-Path $distDir 'Veeam原生汉化安装器.exe'
    & $csc /nologo /target:winexe /platform:x64 `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Web.Extensions.dll `
        "/win32manifest:$(Join-Path $srcDir 'app.manifest')" `
        "/out:$installerOut" `
        (Join-Path $srcDir 'NativeInstaller.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Veeam原生汉化安装器.exe compilation failed.' }

    Write-Output "Build complete: $distDir"
}
finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
