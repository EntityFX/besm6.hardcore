#!/usr/bin/env sh
# Сборка Release и прогон проверок Besm6.Hardcore.
# Запуск из корня hardcore/ (в standalone-репозитории — из корня репозитория):
#   ./verify.sh            # все проверки (включая нативные деки и Dhrystone)
#   ./verify.sh --fast     # без тяжёлых проверок
set -eu
cd "$(dirname "$0")"
dotnet build Besm6.Hardcore.sln -c Release
dotnet run --project tests/Besm6.Hardcore.Checks -c Release --no-build -- "$@"
