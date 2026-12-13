$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework 4.x compiler is required.' }
$sources = @(
    'MasterTrainerGui.cs','TrainerEngine.cs','MasterHookBuilder.cs',
    'DamageHookBuilder.cs','DirectDeathHookBuilder.cs','MoraleHookBuilder.cs',
    'CardReuseHookBuilder.cs','CardReusePlan.cs','OasisReplayHookBuilder.cs',
    'OasisReplayScript.cs','LiveCodeGuards.cs'
) | ForEach-Object { Join-Path $PSScriptRoot $_ }
$outputExe = Join-Path $PSScriptRoot 'Yggdra-Union-Master-Trainer.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /main:YggdraTrainer.TrainerProgram "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')" "/out:$outputExe" @sources
if ($LASTEXITCODE -ne 0) { throw 'Master trainer build failed.' }
Write-Output "Built $outputExe"
