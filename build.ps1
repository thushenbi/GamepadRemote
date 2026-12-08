<#
.SYNOPSIS
运行 Gamepad Remote 测试、探测手柄或生成 Windows x64 发布文件。

.PARAMETER Task
All 先运行测试，再生成发布文件。Test 只运行自动化测试。
Publish 生成 dist\GamepadRemote.exe。Probe 只读检查手柄和前台窗口。
#>
param([ValidateSet('All', 'Test', 'Publish', 'Probe')][string]$Task = 'All')

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $tools = Join-Path $PSScriptRoot '.tools'
    $localDotnet = Join-Path $tools 'dotnet\dotnet.exe'
    $dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }
    $env:DOTNET_CLI_HOME = $tools
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    $env:NUGET_PACKAGES = Join-Path $tools 'nuget'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $tools 'nuget-http'

    if ($Task -in 'All', 'Test', 'Probe') {
        $arguments = @('run', '--project', 'tests', '-c', 'Release')
        if ($Task -eq 'Probe') { $arguments += @('--', '--probe') }
        & $dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "测试或设备检查失败（退出码 $LASTEXITCODE）" }
    }
    if ($Task -in 'All', 'Publish') {
        $arguments = @(
            'publish', 'src/App', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', 'dist',
            '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
            '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None', '-p:DebugSymbols=false'
        )
        & $dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "发布失败（退出码 $LASTEXITCODE）" }
        Get-Item -LiteralPath 'dist\GamepadRemote.exe' | Select-Object FullName, Length
    }
}
finally {
    Pop-Location
}
