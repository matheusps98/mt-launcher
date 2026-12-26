# Gera dist\MT-Launcher.apk só com o SDK do Android e o JDK, sem Gradle nem bibliotecas.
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
& "$tools\aapt2.exe" link -o "$work\base.apk" -I $jar --manifest "$PSScriptRoot\AndroidManifest.xml" --min-sdk-version 26 --target-sdk-version 36 --version-code $code --version-name $version --java "$work\r" "$work\res.zip"; Must
$sources = (Get-ChildItem "$PSScriptRoot\src", "$work\r" -Recurse -Filter *.java).FullName
& "$java\javac.exe" -nowarn -Xlint:-options -encoding UTF-8 --release 11 -classpath $jar -d "$work\classes" $sources; Must
& "$java\jar.exe" cf "$work\classes.jar" -C "$work\classes" .; Must
& "$java\java.exe" -cp "$tools\lib\d8.jar" com.android.tools.r8.D8 --release --min-api 26 --lib $jar --output $work "$work\classes.jar"; Must
& "$java\jar.exe" uf "$work\base.apk" -C $work classes.dex; Must
& "$tools\zipalign.exe" -f 4 "$work\base.apk" "$work\alinhado.apk"; Must

if (-not (Test-Path "$Keys\chave.p12")) {
  New-Item -ItemType Directory -Force $Keys | Out-Null
  $raw = New-Object byte[] 24
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($raw)
  [IO.File]::WriteAllText("$Keys\senha.txt", [Convert]::ToBase64String($raw))
  & "$java\keytool.exe" -genkeypair -keystore "$Keys\chave.p12" -storetype PKCS12 -storepass:file "$Keys\senha.txt" -alias mt -keyalg RSA -keysize 3072 -validity 20000 -dname 'CN=MT Launcher'; Must
  "Chave nova em $Keys. Guarde uma cópia: sem ela, as próximas versões não atualizam esta."
}
& "$java\java.exe" -jar "$tools\lib\apksigner.jar" sign --ks "$Keys\chave.p12" --ks-pass "file:$Keys\senha.txt" --out "$root\dist\MT-Launcher.apk" "$work\alinhado.apk"; Must
& "$java\java.exe" -jar "$tools\lib\apksigner.jar" verify --min-sdk-version 26 "$root\dist\MT-Launcher.apk"; Must
"$version ($code): $([math]::Round((Get-Item "$root\dist\MT-Launcher.apk").Length / 1KB)) KB"
