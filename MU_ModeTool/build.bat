@echo off
setlocal
set PUBLISH=bin\Release\net8.0-windows\win-x86\publish

dotnet publish MU_ModeTool.csproj -c Release -r win-x86 --self-contained true /p:PublishSingleFile=true
if errorlevel 1 (
  echo Build failed. Install the .NET 8 SDK and try again.
  exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "if (Test-Path 'MU-Tools-win-x86.zip') { Remove-Item 'MU-Tools-win-x86.zip' -Force }; Compress-Archive -Path '%PUBLISH%\*' -DestinationPath 'MU-Tools-win-x86.zip' -Force"
if errorlevel 1 (
  echo Could not create update package.
  exit /b 1
)
echo.
echo Build completed.
echo Published executable is in: %PUBLISH%
echo Release asset: MU-Tools-win-x86.zip
echo Publish this ZIP in GitHub Releases with a tag such as v1.0.1.
pause
