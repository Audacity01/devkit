# The demo GIF at the top of the README: `config check` finding two problems and writing them as GitHub Actions
# annotations, then a `config substitute` dry run that lists key names but never a value.
#
# Render it with `docs/demo/render.sh` (Docker, any OS), or run the "Demo GIF" workflow and download the artifact.
# Keep demo.gif under 1 MB: few frames, a short run and no long pauses.

Output demo.gif

Require devkit

Set Shell "bash"
Set FontSize 15
Set Width 1180
Set Height 470
Set Padding 18
Set Framerate 10
Set TypingSpeed 30ms
Set CursorBlink false

Hide
Type "source ./setup.sh && clear"
Enter
Sleep 500ms
Show

Type "cat src/Api/appsettings.Production.json"
Enter
Sleep 2s

Type `devkit config check "**/appsettings*.json" --env-layers --format github`
Enter
Sleep 5s

Type "export ConnectionStrings__Default='Server=db.example.com;Password=s3cr3t'"
Enter
Type "devkit config substitute --files src/Api/appsettings.json --dry-run"
Enter
Sleep 4s
