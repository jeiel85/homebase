<#
.SYNOPSIS
    CI가 만든 릴리스 초안에 서명하고 공개합니다(docs/UPDATE_SIGNING.md).
.DESCRIPTION
    비밀 키가 있는 PC에서 사람이 직접 실행합니다. 태그의 커밋과 패키지 해시를 보여 주고, 키 암호를 물어 서명한 뒤,
    서명 파일을 초안에 올리고, 한 번 더 확인을 받아 공개합니다. gh 로그인과 .NET SDK가 필요합니다.
.EXAMPLE
    .\scripts\sign-release.ps1 -Tag v0.75.0 -KeyFile E:\homebase-update-main.pem
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^v\d+\.\d+\.\d+$')][string]$Tag,
    [Parameter(Mandatory)][string]$KeyFile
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

if (-not (Test-Path -LiteralPath $KeyFile)) { throw "키 파일이 없습니다: $KeyFile" }
$KeyFile = (Resolve-Path -LiteralPath $KeyFile).ProviderPath
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }

$work = Join-Path ([IO.Path]::GetTempPath()) ('homebase_sign_' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Push-Location $root
try {
    Invoke-Native { git fetch --quiet --tags origin } '태그를 가져오지 못했습니다.'
    $commit = Invoke-Native { git rev-parse "$Tag^{commit}" } "$Tag 태그가 없습니다."
    & git merge-base --is-ancestor $commit origin/main
    if ($LASTEXITCODE -ne 0) { throw "$Tag 의 커밋($commit)이 main 에 없습니다. 서명하지 않습니다." }
    # The keys the signing tool checks against are the ones in this folder's source.
    & git diff --quiet $commit -- src/LocalOpsBot.UpdateSigning tools/UpdateSigner
    if ($LASTEXITCODE -ne 0) { throw "이 폴더의 서명 코드·키 목록이 $Tag 와 다릅니다. 'git switch --detach $Tag' 후 다시 실행하세요." }

    $release = Invoke-Native { gh release view $Tag -R $repo --json isDraft,assets } "$Tag 릴리스 초안이 없습니다. release.yml 이 끝났는지 확인하세요." | ConvertFrom-Json
    if (-not $release.isDraft) { Write-Warning "$Tag 는 이미 공개돼 있습니다. 서명만 (다시) 올립니다." }

    $previous = Invoke-Native { gh release list -R $repo --exclude-drafts --exclude-pre-releases --limit 20 --json tagName --jq '.[].tagName' } '릴리스 목록을 읽지 못했습니다.' |
        Where-Object { $_ -match '^v\d+\.\d+\.\d+$' -and [version]$_.Substring(1) -lt [version]$Tag.Substring(1) } |
        Sort-Object { [version]$_.Substring(1) } | Select-Object -Last 1

    Write-Host "`n$Tag 에 들어가는 변경 (직전 릴리스: $previous)" -ForegroundColor Cyan
    if ($previous) { git --no-pager log --format='  %h %ad %an  %s' --date=short "$previous..$commit" }
    Write-Host '모르는 커밋이 있으면 여기서 멈추세요. 서명은 이 내용을 책임진다는 뜻입니다.' -ForegroundColor Yellow
    if ((Read-Host '계속할까요? (y/N)') -ne 'y') { Write-Host '그만둡니다. 바뀐 것은 없습니다.'; return }

    Invoke-Native { gh release download $Tag -R $repo --pattern Homebase-Setup.zip --dir $work } '패키지를 받지 못했습니다.' | Out-Null
    $zip = Join-Path $work 'Homebase-Setup.zip'

    $signArgs = @('sign', $zip, $Tag.Substring(1), $KeyFile)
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

    Invoke-Native { gh release upload $Tag "$zip.sig" -R $repo --clobber } '서명 파일을 올리지 못했습니다.' | Out-Null
    Write-Host '서명 파일을 올렸습니다.' -ForegroundColor Green

    if ($release.isDraft) {
        if ((Read-Host "$Tag 를 지금 공개할까요? 공개하면 설치된 PC와 휴대폰이 업데이트합니다 (y/N)") -ne 'y') {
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
