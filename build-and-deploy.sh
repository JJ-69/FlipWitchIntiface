#!/bin/bash

# Build the project
echo "Building..."
dotnet build -c Release

# Copy DLL and dependencies to BepInEx plugins folder
echo "Deploying to BepInEx..."
cp bin/Release/net472/FlipWitchIntiface.dll ../BepInEx/plugins/
cp bin/Release/net472/Buttplug.dll ../BepInEx/plugins/
cp bin/Release/net472/Newtonsoft.Json.dll ../BepInEx/plugins/

echo "Done! Run the game."
