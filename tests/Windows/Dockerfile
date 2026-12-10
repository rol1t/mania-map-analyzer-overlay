# escape=`
FROM mcr.microsoft.com/dotnet/aspnet:8.0-windowsservercore-ltsc2022 AS test-runtime
FROM mcr.microsoft.com/dotnet/sdk:10.0-windowsservercore-ltsc2022
COPY --from=test-runtime ["C:/Program Files/dotnet/shared/", "C:/Program Files/dotnet/shared/"]
SHELL ["powershell", "-NoProfile", "-Command", "$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue';"]
RUN $node = Join-Path $env:ProgramFiles 'dotnet/node.exe'; `
    Invoke-WebRequest -UseBasicParsing 'https://nodejs.org/dist/v24.19.0/win-x64/node.exe' -OutFile $node; `
    if ((Get-FileHash $node -Algorithm SHA256).Hash -ne '3602f2bb1a10f2cbab4c36886218a33c1ab3db87290e73b033c46c77147d0237') { throw 'Node.js checksum mismatch' }; `
    New-Item -ItemType Directory C:/reports | Out-Null
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 NUGET_PACKAGES=C:/nuget
WORKDIR C:/src
COPY . .
ENTRYPOINT ["powershell", "-NoLogo", "-NoProfile", "-ExecutionPolicy", "RemoteSigned", "-File", "C:\\src\\tests\\Windows\\run.ps1", "-ResultsDirectory", "C:\\reports"]
