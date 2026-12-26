# Gera os APKs só com o SDK do Android e o JDK, sem Gradle nem bibliotecas.
# MT-Launcher.apk vai sem o serviço de acessibilidade, porque o Play Protect barra quem o traz e vem do navegador.
# MT-Launcher-completo.apk tem o serviço, que recebe o controle fora do aplicativo: instale pelo cabo, com adb.
# A chave de assinatura fica fora do repositório: sem a mesma chave, o Android não atualiza o aplicativo já instalado.
param([string]$Keys = "$HOME\.mt-launcher")
$ErrorActionPreference = 'Stop'
$sdk = "$env:LOCALAPPDATA\Android\Sdk"
$tools = (Get-ChildItem "$sdk\build-tools" | Sort-Object { [version]$_.Name } | Select-Object -Last 1).FullName
$jar = (Get-ChildItem "$sdk\platforms\android-*" | Sort-Object { [int]($_.Name -replace '\D') } | Select-Object -Last 1).FullName + '\android.jar'
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = Split-Path (Split-Path (Get-Command javac).Source) }
$java = "$env:JAVA_HOME\bin"
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$root\MTLauncher.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$n = $version.Split('.')
$code = [int]$n[0] * 10000 + [int]$n[1] * 100 + [int]$n[2]
$work = "$root\obj\apk"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force "$work\classes", "$root\dist" | Out-Null
function Must { if ($LASTEXITCODE) { throw "parou com $LASTEXITCODE" } }

& "$tools\aapt2.exe" compile --dir "$PSScriptRoot\res" -o "$work\res.zip"; Must
function Link($manifest, $name) { & "$tools\aapt2.exe" link -o "$work\$name" -I $jar --manifest $manifest --min-sdk-version 26 --target-sdk-version 36 --version-code $code --version-name $version --java "$work\r" "$work\res.zip"; Must }
$full = [IO.File]::ReadAllText("$PSScriptRoot\AndroidManifest.xml")
$plain = [regex]::Replace($full, '(?s)\s*<service android:name="\.Reach".*?</service>', '')
if ($plain -eq $full) { throw 'o serviço Reach não está no manifesto' }
[IO.File]::WriteAllText("$work\AndroidManifest.xml", $plain)
Link "$work\AndroidManifest.xml" 'MT-Launcher.apk'
Link "$PSScriptRoot\AndroidManifest.xml" 'MT-Launcher-completo.apk'
$sources = (Get-ChildItem "$PSScriptRoot\src", "$work\r" -Recurse -Filter *.java).FullName
& "$java\javac.exe" -nowarn -Xlint:-options -encoding UTF-8 --release 11 -classpath $jar -d "$work\classes" $sources; Must
& "$java\jar.exe" cf "$work\classes.jar" -C "$work\classes" .; Must
& "$java\java.exe" -cp "$tools\lib\d8.jar" com.android.tools.r8.D8 --release --min-api 26 --lib $jar --output $work "$work\classes.jar"; Must

if (-not (Test-Path "$Keys\chave.p12")) {
  New-Item -ItemType Directory -Force $Keys | Out-Null
  $raw = New-Object byte[] 24
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($raw)
  [IO.File]::WriteAllText("$Keys\senha.txt", [Convert]::ToBase64String($raw))
  & "$java\keytool.exe" -genkeypair -keystore "$Keys\chave.p12" -storetype PKCS12 -storepass:file "$Keys\senha.txt" -alias mt -keyalg RSA -keysize 3072 -validity 20000 -dname 'CN=MT Launcher'; Must
  "Chave nova em $Keys. Guarde uma cópia: sem ela, as próximas versões não atualizam esta."
}
foreach ($name in 'MT-Launcher.apk', 'MT-Launcher-completo.apk') {
  & "$java\jar.exe" uf "$work\$name" -C $work classes.dex; Must
  & "$tools\zipalign.exe" -f 4 "$work\$name" "$work\alinhado.apk"; Must
  & "$java\java.exe" -jar "$tools\lib\apksigner.jar" sign --ks "$Keys\chave.p12" --ks-pass "file:$Keys\senha.txt" --out "$root\dist\$name" "$work\alinhado.apk"; Must
  & "$java\java.exe" -jar "$tools\lib\apksigner.jar" verify --min-sdk-version 26 "$root\dist\$name"; Must
  "$name $version ($code): $([math]::Round((Get-Item "$root\dist\$name").Length / 1KB)) KB"
}
