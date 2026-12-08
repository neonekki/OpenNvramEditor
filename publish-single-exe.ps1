dotnet publish src/NvramEditor/NvramEditor.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o dist-single
Write-Host "Published single-file executable to dist-single\OpenNvramEditor.exe"
