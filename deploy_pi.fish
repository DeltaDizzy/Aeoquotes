#!/usr/bin/env fish

dotnet publish Aeoquotes.csproj -c Release -r linux-arm64 --self-contained true -o ./deploy/app
scp -r ./deploy/app/* orionpi:~/aeoquotes-staging
echo -e "1. SSH into the Pi\n2. Verify transfer\n3. Overwrite Main Folder\n4. Restart Service"