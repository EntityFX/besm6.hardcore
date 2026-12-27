# Сборка Release и прогон проверок Besm6.Hardcore.
# Запуск из корня hardcore/ (в standalone-репозитории — из корня репозитория):
#   ./verify.ps1            # все проверки (включая нативные деки и Dhrystone)
#   ./verify.ps1 --fast     # без тяжёлых проверок
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$CheckArgs = @())

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Push-Location $root
try {
    dotnet build Besm6.Hardcore.sln -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet run --project tests/Besm6.Hardcore.Checks -c Release --no-build -- @CheckArgs
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
