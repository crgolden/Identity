Set-StrictMode -Version Latest
$script:outputRelativePath = 'Identity.Tests.E2E\bin\Release\net11.0'
$script:settingsRelativePath = 'Identity.Tests.E2E\e2e-settings.json'
$script:reqnrollRelativePath = 'Identity.Tests.E2E\reqnroll.json'
$script:appSettingsRelativePath = 'Identity\appsettings.Development.json'
$script:trxRelativePath = 'TestResults\e2e-tests.trx'
$script:finishedMessageMark = '"testCaseFinished"'
$script:missingFloorFormat = '{0} carries no positive executedTestFloor'
$script:missingTrxFormat = '{0} is missing: the E2E suite never reported'
$script:belowFloorFormat = 'E2E executed {0} and the Cucumber report finished {1}, below the floor of {2}'
$script:leakedFormat = '{0} file(s) left in {1}: artifacts were never finalized'
$script:passedFormat = 'E2E executed {0}, Cucumber report finished {1}, floor {2}; no files left in {3}'

$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$output = Join-Path $repo $script:outputRelativePath
$floor = [int](Get-Content -LiteralPath (Join-Path $repo $script:settingsRelativePath) -Raw | ConvertFrom-Json).executedTestFloor
if ($floor -le 0) {
    Write-Host ($script:missingFloorFormat -f $script:settingsRelativePath)
    exit 1
}
$trx = Join-Path $output $script:trxRelativePath
if (-not (Test-Path -LiteralPath $trx)) {
    Write-Host ($script:missingTrxFormat -f $trx)
    exit 1
}
$executed = [int]([xml](Get-Content -LiteralPath $trx -Raw)).TestRun.ResultSummary.Counters.executed
$messages = Join-Path $output (Get-Content -LiteralPath (Join-Path $repo $script:reqnrollRelativePath) -Raw | ConvertFrom-Json).formatters.message.outputFilePath
$finished = if (Test-Path -LiteralPath $messages) { @(Select-String -LiteralPath $messages -SimpleMatch $script:finishedMessageMark).Count } else { 0 }
if ($executed -lt $floor -or $finished -lt $floor) {
    Write-Host ($script:belowFloorFormat -f $executed, $finished, $floor)
    exit 1
}
$playwright = (Get-Content -LiteralPath (Join-Path $repo $script:appSettingsRelativePath) -Raw | ConvertFrom-Json).PlaywrightSettings
$artifactTemp = [IO.Path]::Combine($output, $playwright.TestResultsFolderName, $playwright.ArtifactsFolderName, $playwright.TempFolderName)
$leaked = if (Test-Path -LiteralPath $artifactTemp) { @(Get-ChildItem -LiteralPath $artifactTemp -Recurse -File).Count } else { 0 }
if ($leaked -gt 0) {
    Write-Host ($script:leakedFormat -f $leaked, $artifactTemp)
    exit 1
}
Write-Host ($script:passedFormat -f $executed, $finished, $floor, $artifactTemp)
exit 0
