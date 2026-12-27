$ErrorActionPreference = 'Stop'
$paths = git -c core.quotePath=false ls-files --cached
if ($LASTEXITCODE -ne 0) { throw 'Cannot list staged files.' }
$bad = $paths | Where-Object { $_ -match '(^|/)\.env($|\.)|^firmware/|(^|/)(id_rsa|id_ed25519|id_ecdsa|id_dsa|\.npmrc|secrets\.json)"?$|\.(bin|rom|cap|dmp|mdmp|pfx|p12|key|pem|hex|fd|img|ppk|jks|kdbx|asc|gpg|pgp)"?$' }
if ($bad) { throw "Remove sensitive files from the Git index: $($bad -join ', ')." }
$large = git -c core.quotePath=false ls-files --cached --format='%(objectsize) %(path)' | Where-Object { [long]($_ -split ' ', 2)[0] -gt 1MB }
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the size of staged files.' }
if ($large) { throw "Remove files over 1 MB from the Git index: $($large -join ', ')." }
$firmware = git grep --cached -a -E -l -e '_FV[H]' -- ':!*.cs'
if ($LASTEXITCODE -eq 0) { throw "Remove firmware images from the Git index: $($firmware -join ', ')." }
if ($LASTEXITCODE -ne 1) { throw 'Cannot scan staged files for firmware images.' }
$keys = git grep --cached -a -i -E -l -e '-----BEGIN (([A-Z0-9]+ )*PRIVATE KEY|PGP PRIVATE KEY BLOCK)-----' --
if ($LASTEXITCODE -eq 0) { throw "Private key detected in: $($keys -join ', ')." }
if ($LASTEXITCODE -ne 1) { throw 'Cannot scan staged files for private keys.' }
$snapshots = git grep --cached -a -i -E -l --all-match -e '"formatVersion"[[:space:]]*:' -e '"board"[[:space:]]*:' -- ':!*.cs'
if ($LASTEXITCODE -eq 0) { throw "Remove PC snapshots from the Git index: $($snapshots -join ', ')." }
if ($LASTEXITCODE -ne 1) { throw 'Cannot scan staged files for snapshots.' }
exit 0
