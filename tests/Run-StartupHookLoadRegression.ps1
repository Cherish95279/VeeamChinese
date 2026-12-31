param(
    [string]$HookPath = '',
    [string]$VeeamRoot = 'C:\Program Files\Veeam\Endpoint Backup'
)

$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($HookPath)) {
    $HookPath = Join-Path $projectRoot 'dist\ChineseHook.dll'
}
$HookPath = [IO.Path]::GetFullPath($HookPath)
$projectPath = Join-Path $PSScriptRoot 'StartupHookLoadFixture.csproj'
$buildRoot = Join-Path $env:TEMP ('VeeamChineseStartupHookLoad_' + [Guid]::NewGuid().ToString('N'))

function Set-StartupHook {
    param(
        [string]$ConfigPath,
        [string]$Value
    )

    $config = Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json
    if ($null -eq $config.runtimeOptions.configProperties) {
        $config.runtimeOptions | Add-Member -NotePropertyName configProperties -NotePropertyValue ([pscustomobject]@{})
    }
    $config.runtimeOptions.configProperties |
        Add-Member -NotePropertyName STARTUP_HOOKS -NotePropertyValue $Value -Force
    $json = $config | ConvertTo-Json -Depth 100
    [IO.File]::WriteAllText($ConfigPath, $json, (New-Object Text.UTF8Encoding($false)))
}

function Invoke-Fixture {
    param(
        [string]$Command,
        [string[]]$CommandArguments,
        [string]$Label
    )

    $previousLog = $env:VEEAM_CHINESE_LOG
    $previousErrorAction = $ErrorActionPreference
    $env:VEEAM_CHINESE_LOG = '1'
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $Command @CommandArguments 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $env:VEEAM_CHINESE_LOG = $previousLog
        $ErrorActionPreference = $previousErrorAction
    }

    $output | ForEach-Object { Write-Output $_ }
    if ($exitCode -ne 0) {
        throw "$Label startup-hook fixture failed with exit code $exitCode."
    }

    $pidLine = $output | Where-Object { "$_" -match '^FIXTURE_PID=(\d+)$' } | Select-Object -Last 1
    if (-not $pidLine -or "$pidLine" -notmatch '^FIXTURE_PID=(\d+)$') {
        throw "$Label fixture did not report its process id."
    }
    $fixturePid = [int]$Matches[1]
    $statusPath = Join-Path $env:TEMP "VeeamChinese\hook-status-$fixturePid.txt"
    if (-not (Test-Path -LiteralPath $statusPath -PathType Leaf)) {
        throw "$Label Hook did not write its load-status file: $statusPath"
    }
    $status = Get-Content -LiteralPath $statusPath -Raw
    Write-Output "$Label STATUS=$($status.Trim())"
    if ($status -notmatch '^Loaded; dictionary=\d+; version=13\.1\.2\.812') {
        throw "$Label Hook load status is invalid."
    }
}

function Add-HookDependency {
    param(
        [string]$DepsPath,
        [string]$RuntimeFileName
    )

    $deps = Get-Content -LiteralPath $DepsPath -Raw | ConvertFrom-Json
    $patched = $false
    foreach ($targetProperty in $deps.targets.PSObject.Properties) {
        foreach ($packageProperty in $targetProperty.Value.PSObject.Properties) {
            $runtime = $packageProperty.Value.runtime
            if ($null -eq $runtime -or $null -eq $runtime.PSObject.Properties[$RuntimeFileName]) {
                continue
            }
            $runtime |
                Add-Member -NotePropertyName 'ChineseHook.dll' -NotePropertyValue ([pscustomobject]@{}) -Force
            $patched = $true
        }
    }
    if (-not $patched) {
        throw "Runtime file $RuntimeFileName was not found in $DepsPath"
    }
    $json = $deps | ConvertTo-Json -Depth 100
    [IO.File]::WriteAllText($DepsPath, $json, (New-Object Text.UTF8Encoding($false)))
}

function Get-HighestRuntimePath {
    param(
        [string]$BasePath
    )

    $directory = Get-ChildItem -LiteralPath $BasePath -Directory |
        Sort-Object { [version]$_.Name } -Descending |
        Select-Object -First 1
    if ($null -eq $directory) {
        throw "No runtime is installed under $BasePath"
    }
    return $directory.FullName
}

try {
    if (-not (Test-Path -LiteralPath $HookPath -PathType Leaf)) {
        throw "找不到中文 Hook：$HookPath"
    }

    [void][IO.Directory]::CreateDirectory($buildRoot)

    $frameworkDir = Join-Path $buildRoot 'framework'
    $frameworkObj = Join-Path $buildRoot 'framework-obj\'
    & dotnet build $projectPath --configuration Release --output $frameworkDir --nologo `
        "-p:BaseIntermediateOutputPath=$frameworkObj"
    if ($LASTEXITCODE -ne 0) {
        throw 'Framework-dependent fixture build failed.'
    }

    Copy-Item -LiteralPath $HookPath -Destination (Join-Path $frameworkDir 'ChineseHook.dll')
    $frameworkConfig = Join-Path $frameworkDir 'VeeamChineseFixture.runtimeconfig.json'
    Set-StartupHook -ConfigPath $frameworkConfig -Value $HookPath
    Invoke-Fixture -Command 'dotnet' `
        -CommandArguments @((Join-Path $frameworkDir 'VeeamChineseFixture.dll')) `
        -Label 'ABSOLUTE'

    $frameworkDeps = Join-Path $frameworkDir 'VeeamChineseFixture.deps.json'
    Add-HookDependency -DepsPath $frameworkDeps -RuntimeFileName 'VeeamChineseFixture.dll'
    Set-StartupHook -ConfigPath $frameworkConfig -Value 'ChineseHook'
    Invoke-Fixture -Command 'dotnet' `
        -CommandArguments @((Join-Path $frameworkDir 'VeeamChineseFixture.dll')) `
        -Label 'APP_BASE'

    $selfContainedDir = Join-Path $buildRoot 'self-contained'
    & dotnet build $projectPath --configuration Release --output $selfContainedDir `
        --no-restore --nologo "-p:BaseIntermediateOutputPath=$frameworkObj" `
        "-p:AssemblyName=Veeam.EndPoint.Recovery"
    if ($LASTEXITCODE -ne 0) {
        throw 'Recovery fixture build failed.'
    }

    $coreRuntime = Get-HighestRuntimePath 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App'
    $desktopRuntime = Get-HighestRuntimePath 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App'
    $hostFxr = Get-HighestRuntimePath 'C:\Program Files\dotnet\host\fxr'
    Copy-Item -Path (Join-Path $coreRuntime '*') -Destination $selfContainedDir -Force
    Copy-Item -Path (Join-Path $desktopRuntime '*') -Destination $selfContainedDir -Force
    Copy-Item -LiteralPath (Join-Path $hostFxr 'hostfxr.dll') -Destination $selfContainedDir -Force

    Copy-Item -LiteralPath $HookPath -Destination (Join-Path $selfContainedDir 'ChineseHook.dll')
    $recoveryConfigSource = Join-Path $VeeamRoot 'Files\x64\Veeam.EndPoint.Recovery.runtimeconfig.json'
    $recoveryConfig = Join-Path $selfContainedDir 'Veeam.EndPoint.Recovery.runtimeconfig.json'
    Copy-Item -LiteralPath $recoveryConfigSource -Destination $recoveryConfig -Force
    Set-StartupHook -ConfigPath $recoveryConfig -Value 'ChineseHook'
    $recoveryDepsSource = Join-Path $VeeamRoot 'Files\x64\Veeam.EndPoint.Recovery.deps.json'
    $recoveryDeps = Join-Path $selfContainedDir 'Veeam.EndPoint.Recovery.deps.json'
    Copy-Item -LiteralPath $recoveryDepsSource -Destination $recoveryDeps -Force
    Add-HookDependency -DepsPath $recoveryDeps -RuntimeFileName 'Veeam.EndPoint.Recovery.dll'
    Invoke-Fixture -Command (Join-Path $selfContainedDir 'Veeam.EndPoint.Recovery.exe') `
        -CommandArguments @() -Label 'SELF_CONTAINED_RECOVERY'
}
finally {
    if (Test-Path -LiteralPath $buildRoot) {
        $resolvedTemp = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
        $resolvedBuild = [IO.Path]::GetFullPath($buildRoot).TrimEnd('\') + '\'
        if ($resolvedBuild.StartsWith($resolvedTemp, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $buildRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Output 'PASS: absolute, app-base, and self-contained Recovery Startup Hook loading'
