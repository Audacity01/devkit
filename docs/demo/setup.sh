# Sourced by demo.tape before the recording starts: a small project with an appsettings.json and an environment
# file that has two problems (a misspelt override and a key set twice), in a fresh temporary directory.
# The files are written here rather than committed, so the repository's own JSON check never sees them.

demo="$(mktemp -d)"
mkdir -p "$demo/src/Api"

cat > "$demo/src/Api/appsettings.json" <<'EOF'
{
  // shared by every environment
  "Logging": { "LogLevel": { "Default": "Information" } },
  "ConnectionStrings": { "Default": "" },
  "AllowedHosts": "*",
}
EOF

cat > "$demo/src/Api/appsettings.Production.json" <<'EOF'
{
  "Loging": { "LogLevel": { "Default": "Warning" } },
  "ConnectionStrings": { "Default": "Server=prod;Password=hunter2" },
  "allowedHosts": "example.com",
  "AllowedHosts": "contoso.com"
}
EOF

cd "$demo" || return
PS1='$ '
