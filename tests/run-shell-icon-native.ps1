$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('DeskDecor-shell-icon-native-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($testRoot)
try {
    $testOutput = Join-Path $testRoot 'ShellIconNativeRegression.exe'
    & $compiler /nologo /target:exe /platform:x64 /r:System.dll /r:System.Drawing.dll /codepage:65001 ("/out:" + $testOutput) `
        (Join-Path $projectRoot 'ShellIconCache.cs') (Join-Path $PSScriptRoot 'ShellIconNativeRegression.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Native icon regression compilation failed' }
    & $testOutput $testRoot --prepare
    if ($LASTEXITCODE -ne 0) { throw 'Native icon fixture preparation failed' }
    # These executable fixtures supply real icon resources; they are never launched.
    foreach ($color in @('red', 'blue')) {
        & $compiler /nologo /target:exe /platform:x64 ("/win32icon:" + (Join-Path $testRoot ($color + '.ico'))) `
            ("/out:" + (Join-Path $testRoot ($color + '.exe'))) (Join-Path $testRoot 'TargetStub.cs')
        if ($LASTEXITCODE -ne 0) { throw ('Native icon executable fixture compilation failed: ' + $color) }
    }
    & $testOutput $testRoot
    if ($LASTEXITCODE -ne 0) { throw 'Native icon regressions failed' }
}
finally {
    $resolved = [IO.Path]::GetFullPath($testRoot)
    if ([IO.Path]::GetDirectoryName($resolved).TrimEnd('\') -ine [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or
        [IO.Path]::GetFileName($resolved) -notmatch '^DeskDecor-shell-icon-native-[0-9a-f]{32}$') {
        throw 'Unexpected native icon fixture cleanup path'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
    Write-Output ('CLEANUP: removed native icon temporary directory ' + $resolved)
}
