$ErrorActionPreference = 'Stop'

$repositoryRoot = $PSScriptRoot
$releaseDirectory = Join-Path $repositoryRoot 'Release'

$releases = @(
    @{
        Name = 'BalancedMeds'
        Solution = 'BalancedMeds\BalancedMeds.sln'
        Archive = 'BalancedMeds\bin\Release\BalancedMeds_v5_0_0.zip'
    }
    @{
        Name = 'BetterAttachments'
        Solution = 'BetterAttachments\BetterAttachments.sln'
        Archive = 'BetterAttachments\dist\BetterAttachments_v2-0-0.zip'
    }
    @{
        Name = 'FullAutoGuns'
        Solution = 'FullAutoGuns\FullAutoGuns.sln'
        Archive = 'FullAutoGuns\bin\Release\FullAutoGuns_v5_0_0.zip'
    }
    @{
        Name = 'Gunwright'
        Solution = 'Gunwright\SPTarkov.Gunwright.sln'
        Archive = 'Gunwright\Build\Gunwright-v2_0_0.zip'
    }
    @{
        Name = 'ReadableKeys'
        Solution = 'ReadableKeys\ReadableKeys.sln'
        Archive = 'ReadableKeys\bin\Release\ReadableKeys_v5_0_0.zip'
    }
    @{
        Name = 'TacticalComfort'
        Solution = 'TacticalComfort\TacticalComfort.sln'
        Archive = 'TacticalComfort\dist\TacticalComfort_v2-0-0.zip'
    }
    @{
        Name = 'UsefulFoodsAndDrinks'
        Solution = 'UsefulFoodsAndDrinks\UsefulFoodsAndDrinks.sln'
        Archive = 'UsefulFoodsAndDrinks\bin\Release\UsefulFoodsAndDrinks_v5_0_0.zip'
    }
)

New-Item -ItemType Directory -Path $releaseDirectory -Force | Out-Null
$failures = [System.Collections.Generic.List[string]]::new()

foreach ($release in $releases) {
    $solutionPath = Join-Path $repositoryRoot $release.Solution
    $archivePath = Join-Path $repositoryRoot $release.Archive

    Write-Host "Building $($release.Name)..."
    & dotnet build $solutionPath --configuration Release --nologo
    if ($LASTEXITCODE -ne 0) {
        $failures.Add("$($release.Name): build failed with exit code $LASTEXITCODE")
        continue
    }

    if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf)) {
        $failures.Add("$($release.Name): build succeeded but archive was not found at $archivePath")
        continue
    }

    Copy-Item -LiteralPath $archivePath -Destination $releaseDirectory -Force
    Write-Host "Created $(Join-Path $releaseDirectory (Split-Path -Leaf $archivePath))"
}

if ($failures.Count -gt 0) {
    Write-Error ("Release build failures:`n - " + ($failures -join "`n - "))
    exit 1
}

Write-Host "All release archives are in $releaseDirectory"
