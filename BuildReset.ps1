param([string]$Log='build-crop11.log')
$u='C:/Program Files/Unity/Hub/Editor/6000.3.14f1/Editor/Unity.exe'
$proj=$PSScriptRoot
$job=Start-Process -FilePath $u -ArgumentList @('-batchmode','-quit','-projectPath',('"{0}"' -f $proj),'-executeMethod','PreproductionBuild.Build','-logFile',('"{0}/{1}"' -f $proj,$Log)) -Wait -PassThru -WindowStyle Hidden
Get-Content -LiteralPath (Join-Path $proj $Log) -Tail 12
exit $job.ExitCode
