<#
.SYNOPSIS
    CI가 만든 릴리스 초안에 서명하고 공개합니다(docs/UPDATE_SIGNING.md).
.DESCRIPTION
    비밀 키가 있는 PC에서 사람이 직접 실행합니다. 태그의 커밋과 패키지 해시를 보여 주고, 키 암호를 물어 서명한 뒤,
    서명 파일을 초안에 올리고, 한 번 더 확인을 받아 공개합니다. gh 로그인과 .NET SDK가 필요합니다.

    -SavePassword 로 암호를 저장해 두면 -Unattended 가 묻지 않고 서명하고 공개합니다. 확인할 사람이 없는 만큼 더 엄격하게
    검사하고, -ExpectedCommit 이 없으면 들어가는 변경만 보여 주고 끝냅니다.
.EXAMPLE
    .\scripts\sign-release.ps1 -Tag v0.75.0 -KeyFile E:\homebase-update-main.pem
.EXAMPLE
    .\scripts\sign-release.ps1 -SavePassword
.EXAMPLE
    .\scripts\sign-release.ps1 -Unattended -Tag v0.79.0 -ExpectedCommit <태그를 단 머지 커밋의 SHA 40자>
#>
param(
    [ValidatePattern('^v\d+\.\d+\.\d+$')][string]$Tag,
    [string]$KeyFile,
    [switch]$SavePassword,
    [switch]$Unattended,
    [ValidatePattern('^[0-9a-f]{40}$')][string]$ExpectedCommit
)

$ErrorActionPreference = 'Stop'
$repo = 'jeiel85/homebase'
$keyList = 'src/LocalOpsBot.UpdateSigning/trusted-update-keys.txt'
$root = Split-Path -Parent $PSScriptRoot

function Invoke-Native([scriptblock]$Command, [string]$Failure) {
    $out = & $Command
    if ($LASTEXITCODE -ne 0) { throw $Failure }
    return $out
}

if ($Unattended -and -not $Tag) { throw '-Unattended 에는 -Tag 가 필요합니다.' }
if ($ExpectedCommit -and -not $Unattended) { throw '-ExpectedCommit 은 -Unattended 와 함께 씁니다.' }
$auto = -not $Tag
$strict = $auto -or $Unattended
$passwordFile = Join-Path $root '.keystore\update-key.password'
if (-not $KeyFile) {
    $KeyFile = $env:HOMEBASE_UPDATE_KEY_FILE
    $pathFile = Join-Path $root '.keystore\update-key.path'
    if (-not $KeyFile -and (Test-Path -LiteralPath $pathFile)) {
        $KeyFile = (Get-Content -LiteralPath $pathFile -Raw -Encoding UTF8).Trim()
    }
    if (-not $KeyFile) { throw 'HOMEBASE_UPDATE_KEY_FILE 또는 .keystore\update-key.path에 기본 키 경로를 지정하세요.' }
}
if (-not (Test-Path -LiteralPath $KeyFile -PathType Leaf)) { throw "키 파일이 없습니다: $KeyFile" }
$KeyFile = (Resolve-Path -LiteralPath $KeyFile).ProviderPath
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }

if ($SavePassword) {
    Push-Location $root
    try {
        New-Item -ItemType Directory -Path (Split-Path -Parent $passwordFile) -Force | Out-Null
        & $dotnet run --project tools/UpdateSigner -c Release -- save-password $KeyFile $passwordFile
        if ($LASTEXITCODE -ne 0) { throw '암호를 저장하지 못했습니다.' }
    } finally { Pop-Location }
    return
}
if ($Unattended -and -not (Test-Path -LiteralPath $passwordFile -PathType Leaf)) {
    throw '저장된 암호가 없습니다. 먼저 직접 .\scripts\sign-release.ps1 -SavePassword 를 실행하세요.'
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('homebase_sign_' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Push-Location $root
try {
    if ($strict) {
        $list = Invoke-Native { gh release list -R $repo --limit 100 --json tagName,isDraft,isPrerelease } '릴리스 목록을 읽지 못했습니다. gh auth status를 확인하세요.' | ConvertFrom-Json
        $stable = @($list | Where-Object { !$_.isPrerelease -and $_.tagName -cmatch '^v\d+\.\d+\.\d+$' })
        if ($auto) {
            $drafts = @($stable | Where-Object { $_.isDraft })
            if (!$drafts.Count) { Write-Host '서명할 정식 릴리스 초안이 없습니다.'; return }
            if ($drafts.Count -gt 1) { throw "초안이 여러 개입니다. -Tag로 선택하세요. $($drafts.tagName -join ', ')" }
            $Tag = $drafts[0].tagName
        }
        $latest = $stable | Where-Object { !$_.isDraft } | Sort-Object { [version]$_.tagName.Substring(1) } | Select-Object -Last 1
        if (!$latest -or [version]$Tag.Substring(1) -le [version]$latest.tagName.Substring(1)) {
            throw "$Tag 이전의 최신 공개 버전을 확인할 수 없습니다. 공개 버전과 초안을 확인하세요."
        }
    }
    Invoke-Native { git fetch --quiet --tags origin } '태그를 가져오지 못했습니다.'
    $commit = Invoke-Native { git rev-parse "$Tag^{commit}" } "$Tag 태그가 없습니다."
    & git merge-base --is-ancestor $commit origin/main
    if ($LASTEXITCODE -ne 0) { throw "$Tag 의 커밋($commit)이 main 에 없습니다. 서명하지 않습니다." }
    # The keys the signing tool checks against are the ones in this folder's source.
    & git diff --quiet $commit -- src/LocalOpsBot.UpdateSigning tools/UpdateSigner
    if ($LASTEXITCODE -ne 0) { throw "이 폴더의 서명 코드·키 목록이 $Tag 와 다릅니다. 'git switch --detach $Tag' 후 다시 실행하세요." }

    $release = Invoke-Native { gh release view $Tag -R $repo --json isDraft,isPrerelease,assets } "$Tag 릴리스 초안이 없습니다. release.yml 이 끝났는지 확인하세요." | ConvertFrom-Json
    if ($strict) {
        if (!$release.isDraft -or $release.isPrerelease -or $release.assets.name -contains 'Homebase-Setup.zip.sig') {
            throw "$Tag 서명되지 않은 정식 초안만 자동 처리합니다."
        }
        foreach ($name in 'Homebase-Setup.zip','Homebase-Setup.exe','Homebase-Mobile.apk','update.json','Homebase-Setup.zip.sha256','bootstrap.ps1','appsettings.example.json') {
            if ($release.assets.name -notcontains $name) { throw "$name 업로드가 끝난 뒤 다시 실행하세요." }
        }
    }
    if ($Unattended) {
        # Nobody looks at the draft, so: built by release.yml from this very commit, and no file replaced by hand since.
        $runs = Invoke-Native { gh run list -R $repo --workflow release.yml --commit $commit --event push --json headBranch,status,conclusion } '릴리스 빌드 기록을 읽지 못했습니다.' | ConvertFrom-Json
        if (-not @($runs | Where-Object { $_.headBranch -eq $Tag -and $_.status -eq 'completed' -and $_.conclusion -eq 'success' }).Count) {
            throw "$Tag 의 release.yml 이 성공으로 끝나지 않았습니다."
        }
        $found = Invoke-Native { gh api "repos/$repo/releases?per_page=100" } '릴리스 파일 정보를 읽지 못했습니다.' | ConvertFrom-Json
        $files = @(($found | Where-Object { $_.tag_name -eq $Tag }).assets)
        $foreign = @($files | Where-Object { $_.uploader.login -ne 'github-actions[bot]' })
        if ($foreign.Count) { throw "CI가 올리지 않은 파일이 있습니다: $($foreign.name -join ', ')" }
        $digest = ($files | Where-Object { $_.name -eq 'Homebase-Setup.zip' }).digest
        if ($digest -notmatch '^sha256:[0-9a-f]{64}$') { throw 'Homebase-Setup.zip 의 SHA-256을 확인할 수 없습니다.' }
    }
    if (-not $release.isDraft) { Write-Warning "$Tag 는 이미 공개돼 있습니다. 서명만 (다시) 올립니다." }

    $previous = Invoke-Native { gh release list -R $repo --exclude-drafts --exclude-pre-releases --limit 20 --json tagName --jq '.[].tagName' } '릴리스 목록을 읽지 못했습니다.' |
        Where-Object { $_ -match '^v\d+\.\d+\.\d+$' -and [version]$_.Substring(1) -lt [version]$Tag.Substring(1) } |
        Sort-Object { [version]$_.Substring(1) } | Select-Object -Last 1

    Write-Host "`n$Tag 에 들어가는 변경 (직전 릴리스: $previous)" -ForegroundColor Cyan
    if ($strict -and $previous -ne $latest.tagName) { throw '공개 버전 목록이 달라졌습니다. 다시 확인하세요.' }
    if ($previous) { Invoke-Native { git --no-pager log --format='  %h %ad %an  %s' --date=short "$previous..$commit" } '변경 내역을 확인할 수 없습니다.' }
    Write-Host '모르는 커밋이 있으면 여기서 멈추세요. 서명은 이 내용을 책임진다는 뜻입니다.' -ForegroundColor Yellow
    if ($Unattended) {
        if (-not $ExpectedCommit) { Write-Host "아직 서명하지 않았습니다. 위 변경을 모두 확인했으면 -ExpectedCommit $commit 을 붙여 다시 실행하세요."; return }
        if ($ExpectedCommit -ne $commit) { throw "$Tag 는 $commit 을 가리킵니다. 확인한 커밋($ExpectedCommit)과 다릅니다. 서명하지 않습니다." }
    }
    elseif ($auto) { Write-Host '암호를 입력하면 서명 파일이 초안에 올라갑니다. 취소하려면 Ctrl+C를 누르세요.' }
    elseif ((Read-Host '계속할까요? (y/N)') -ne 'y') { Write-Host '그만둡니다. 바뀐 것은 없습니다.'; return }

    Invoke-Native { gh release download $Tag -R $repo --pattern Homebase-Setup.zip --dir $work } '패키지를 받지 못했습니다.' | Out-Null
    $zip = Join-Path $work 'Homebase-Setup.zip'

    if ($Unattended -and (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $digest.Substring(7)) {
        throw '받은 패키지가 CI가 올린 파일과 다릅니다. 서명하지 않습니다.'
    }

    $signArgs = @('sign', $zip, $Tag.Substring(1), $KeyFile)
    if ($Unattended) { $signArgs = @('sign-saved') + $signArgs[1..3] + $passwordFile }
    if ($previous) {
        # Versions before v0.75.0 have no key list: they don't check signatures.
        if (Invoke-Native { git ls-tree --name-only $previous -- $keyList } "$previous 의 파일 목록을 읽지 못했습니다.") {
            $old = Invoke-Native { git show "${previous}:$keyList" } "$previous 의 키 목록을 읽지 못했습니다."
            $oldList = Join-Path $work 'previous-keys.txt'
            [IO.File]::WriteAllLines($oldList, [string[]]$old)
            $signArgs += $oldList
        }
    }
    # Not through Invoke-Native: the tool asks for the password on this console.
    & $dotnet run --project tools/UpdateSigner -c Release -- @signArgs
    if ($LASTEXITCODE -ne 0) { throw '서명하지 못했습니다. 릴리스는 그대로입니다.' }

    $uploadOptions = @()
    if (!$strict) { $uploadOptions += '--clobber' }
    Invoke-Native { gh release upload $Tag "$zip.sig" -R $repo @uploadOptions } '서명 파일을 올리지 못했습니다.' | Out-Null
    Write-Host '서명 파일을 올렸습니다.' -ForegroundColor Green

    if ($release.isDraft) {
        if (!$Unattended -and (Read-Host "$Tag 를 지금 공개할까요? 공개하면 설치된 PC와 휴대폰이 업데이트합니다 (y/N)") -ne 'y') {
            Write-Host "초안으로 남겼습니다. 공개: gh release edit $Tag -R $repo --draft=false --latest"
            return
        }
        Invoke-Native { gh release edit $Tag -R $repo --draft=false --latest } '공개하지 못했습니다.' | Out-Null
        Write-Host "$Tag 를 공개했습니다." -ForegroundColor Green
    }
} finally {
    Pop-Location
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
