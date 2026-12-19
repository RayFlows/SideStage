#!/bin/bash
# 发布一次只替换一个文件。输入来自标准输入，脚本和公钥留在站点公开目录之外。
# 服务器只验签，签名由维护者在本机完成。根目录与历史目录均由 root 管理。
set -euo pipefail
umask 077
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
cd /srv/sidetto
case "${1:-}" in
    notices) protocol=v1; limit=1 ;;
    updates) protocol=v1; limit=2 ;;
    compatibility) protocol=v2; limit=16 ;;
    manifest) protocol=v2 ;;
    *) echo '请输入 notices、updates、compatibility 或 manifest。' >&2; exit 2 ;;
esac
name=$1
exec 9>ops/publish.lock
flock -n 9
work=$(mktemp -d ops/.check.XXXXXXXX)
trap 'rm -f -- "$work/envelope" "$work/data" "$work/signature"; rmdir -- "$work"' EXIT
head -c 131073 > "$work/envelope"
test "$(stat -c %s "$work/envelope")" -le 131072
jq -se 'length == 1 and (.[0] | keys == ["payload","signature"] and (.payload|type=="string") and (.signature|type=="string"))' "$work/envelope" >/dev/null
jq -r .payload "$work/envelope" | base64 -d > "$work/data"
jq -r .signature "$work/envelope" | base64 -d > "$work/signature"
openssl dgst -sha256 -verify ops/public.pem -signature "$work/signature" \
    -sigopt rsa_padding_mode:pss -sigopt rsa_pss_saltlen:digest "$work/data"
if [[ $name == manifest ]]; then
    # 文件基线随原始安装包永久存档。同版本只允许重复上传完全相同的文件。
    version=$(jq -er '
        def digest: type == "string" and test("\\A[a-f0-9]{64}\\z");
        def size: type == "number" and . > 0 and . <= 314572800 and . == floor;
        select(.kind == "sidetto/v2/manifest" and .architecture == "win-x64" and
            (.version | length <= 64 and test("\\A[0-9]+\\.[0-9]+\\.[0-9]+(-(alpha|beta|rc)\\.[0-9]+)?\\z")) and
            (.build | test("\\A[a-f0-9]{32}\\z")) and (.sha256 | digest) and (.size | size) and
            (.installer == "SideStage-\(.version)-Setup-x64.exe" or .installer == "Sidetto-\(.version)-Setup-x64.exe") and
            (.files | type == "array" and length > 0 and length <= 256 and
                (unique_by(.path | ascii_downcase) | length) == length and
                all(.[]; (.sha256 | digest) and (.size | size) and
                    (.path | test("\\A([a-zA-Z0-9_-]+/)*[a-zA-Z0-9_-][a-zA-Z0-9_.-]*[a-zA-Z0-9]\\z")))))
        | .version' "$work/data")
    target="public/v2/manifests/$version.json"
else
    jq -e --arg kind "sidetto/$protocol/$name" --argjson limit "$limit" '
        .kind == $kind and (.issued|type=="number") and (.expires|type=="number") and
        .issued > 0 and .issued <= now and now < .expires and .expires - .issued <= 7776000 and
        (.items|type=="array") and (.items|length) <= $limit
    ' "$work/data" >/dev/null
    target="public/$protocol/$name.json"
fi
if [ -f "$target" ]; then
    if cmp -s "$target" "$work/envelope"; then exit 0; fi
    if [[ $name == manifest ]]; then echo '该版本已有文件清单，请核对构建。' >&2; exit 1; fi
    old=$(jq -r .payload "$target" | base64 -d | jq -er .issued)
    test "$(jq -er .issued "$work/data")" -gt "$old"
    install -m 0600 "$target" "archive/$name.previous.json"
fi
# 同一文件系统内原子替换。已打开的请求仍能读完旧文件。
chgrp www-data "$work/envelope"
chmod 0640 "$work/envelope"
mv -T -- "$work/envelope" "$target"
sha256sum "$target"
