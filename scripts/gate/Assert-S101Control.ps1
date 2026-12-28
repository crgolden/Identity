param([Parameter(Mandatory)][string]$BackupPath)
Set-StrictMode -Version Latest
$script:projectRelativePath = 'Identity\Identity.csproj'
$script:includePattern = '(?m)^[ \t]*<AdditionalFiles Include="\.\.\\CustomDictionary\.xml" />\r?\n'
$script:expectedNames = 'ICAPTCHAService', 'ReCAPTCHAService', 'ReCAPTCHAOptions', 'CAPTCHAVerdict'
$script:findingFormat = "S101[^\r\n]*'{0}'"
$script:nameSeparator = ', '
$script:restoredMessage = 'Restored Identity.csproj from the backup an interrupted S101 control left behind'
$script:missingIncludeMessage = 'the CustomDictionary.xml AdditionalFiles include is absent from Identity.csproj'
$script:unrestoredFormat = 'the control could not restore Identity.csproj; its bytes are in {0}'
$script:unnamedFormat = 'S101 named {0} of {1} without the dictionary, so the dictionary is not what silences it'
$script:passedFormat = 'S101 named all {0} without the dictionary: {1}'

$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$project = Join-Path $repo $script:projectRelativePath
if (Test-Path -LiteralPath $BackupPath) {
    [IO.File]::WriteAllBytes($project, [IO.File]::ReadAllBytes($BackupPath))
    Remove-Item -LiteralPath $BackupPath -Force
    Write-Host $script:restoredMessage
}
$projectBytes = [IO.File]::ReadAllBytes($project)
$projectText = [IO.File]::ReadAllText($project)
if ($projectText -notmatch $script:includePattern) {
    Write-Host $script:missingIncludeMessage
    exit 1
}
$named = @()
[IO.File]::WriteAllBytes($BackupPath, $projectBytes)
try {
    [IO.File]::WriteAllText($project, ($projectText -replace $script:includePattern))
    $controlLog = (dotnet build "$project" --configuration Release 2>&1 | Out-String)
    $named = @($script:expectedNames | Where-Object { $controlLog -match ($script:findingFormat -f $_) })
}
finally {
    [IO.File]::WriteAllBytes($project, $projectBytes)
}
if (-not [Linq.Enumerable]::SequenceEqual([IO.File]::ReadAllBytes($project), $projectBytes)) {
    Write-Host ($script:unrestoredFormat -f $BackupPath)
    exit 1
}
Remove-Item -LiteralPath $BackupPath -Force
if ($named.Count -ne $script:expectedNames.Count) {
    Write-Host ($script:unnamedFormat -f $named.Count, $script:expectedNames.Count)
    exit 1
}
Write-Host ($script:passedFormat -f $named.Count, ($named -join $script:nameSeparator))
exit 0
