$ErrorActionPreference = 'Continue'
Set-Location 'E:\Software Projects\shotlink'
& dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj --nologo --logger "console;verbosity=normal" 2>&1 | Tee-Object -File 'tests/test_run_baseline.txt'
