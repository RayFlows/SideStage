# Sidetto 的项目公告和版本清单

假如有个问题只影响 `v0.3.0-beta.6`，可以单独给这个版本发一条公告。用户下次打开应用时就能看到，点过「我知道了」之后，同一条公告只显示一次。公告从 `v0.3.0-beta.6` 开始提供。

## 服务器上放了什么？

`sidetto.scumaker.com` 由 Nginx 提供服务。`/v1/notices.json` 和 `/v1/updates.json` 继续给旧版使用。`v0.3.0` 正式版开始，检查更新时会同时读取 `/v2/compatibility.json`。用户正在用哪个版本、有没有接收测试版推送和公告已读记录都留在本机。

| 位置 | 用途 |
| --- | --- |
| `/srv/sidetto/public/v1/` | 已签名的公告和版本清单，Nginx 只读 |
| `/srv/sidetto/public/v2/compatibility.json` | 哪些版本需要先过渡，哪些更新要暂停 |
| `/srv/sidetto/public/v2/manifests/` | 每个发行版对应的安装文件清单 |
| `/srv/sidetto/ops/` | 维护脚本、公钥、站点配置和这份说明，仅 root 可读 |
| `/srv/sidetto/archive/` | 上一次替换的文件，供核对和恢复内容 |
| `/srv/sidetto/acme/` | Certbot 验证这个域名时使用的临时文件 |
| `/etc/nginx/conf.d/sidetto.conf` | 由 `http.conf` 和 `https.conf` 组成的站点配置 |
| `/etc/letsencrypt/renewal-hooks/deploy/reload-sidetto-nginx` | 只在这个域名换证后检查并重载 Nginx |

## 怎么发一条公告？

1. 在维护者电脑上打开 PowerShell 7.4 或更高版本，进入仓库根目录。`SIDESTAGE_UPDATE_SIGNER` 沿用打安装包时选的证书指纹。签名私钥始终留在 Windows 证书库里。
2. 下面这条命令只在本机生成文件。省略起止版本就适用于所有接入公告的版本。每次生成都使用一个新目录，便于核对发布内容。

```powershell
$output = Join-Path $PWD "artifacts/feed/$([guid]::NewGuid().ToString('N'))"
./packaging/feed/New-ProjectFeed.ps1 -Kind notices -OutputDirectory $output -Days 7 `
    -Title '更新服务维护' -Body '维护期间可以正常连接子会话，稍后再检查更新即可。' `
    -MinVersion 0.3.0 -MaxVersion 0.3.0
```

3. 核对文案和时间范围后，把 `notices.json` 单独传到服务器上自己创建的私有工作目录。在该目录运行 `sudo /srv/sidetto/ops/publish.sh notices < notices.json`。脚本验签后替换单个文件，回读 HTTPS 文件并核对 SHA-256 后即可清理这次的上传文件。日常发布无需重载 Nginx。
4. 撤回公告时生成一份新的空清单，使用 `-Kind notices -Empty`，再按第 3 步发布。想恢复旧文案，可以从 `archive` 核对旧内容再重新签名。客户端用签发时间记录已读状态，重新发布相同文案会再提醒一次。

## 怎么发布更新？

1. 先把发行版同步到 GitHub 和 CNB。本地保留对应的 `artifacts/releases/版本号/` 和 `docs/releases/v版本号.md`。
2. 用 `-Kind updates -Version 0.3.0` 生成正式版清单。有更新的测试版时可以同时传 `-Version 0.3.0,0.3.1-beta.1`。仓库迁移后通过 `-Github` 和 `-Cnb` 指定新的仓库路径。工具会回读两个平台的安装包、校验清单和签名。
3. 核对后在服务器上运行 `sudo /srv/sidetto/ops/publish.sh updates < updates.json`。清单默认有效 30 天，最长 90 天。未提供适用的新版本、过期或站点暂时不可用时，客户端继续检查 GitHub 和 CNB。

## 有些用户需要先升一个过渡版本怎么办？

假如我们准备发 `v0.5.0`，发现 `v0.3.0` 到 `v0.3.4` 的用户需要先升到 `v0.3.5`，就可以在发新版之前先发布下面这条规则。这里的版本号只用来举例。

```powershell
$output = Join-Path $PWD "artifacts/feed/$([guid]::NewGuid().ToString('N'))"
$rules = @(
    @{ action='route'; channel='all'; minVersion='0.3.0'; maxVersion='0.3.4'; target='0.3.5' }
)
./packaging/feed/New-ProjectFeed.ps1 -Kind compatibility -Rules $rules -OutputDirectory $output
```

工具会回读 `v0.3.5` 在两个仓库上的附件。核对无误后，按上面发布公告的方式把 `compatibility.json` 单独传到服务器，运行 `sudo /srv/sidetto/ops/publish.sh compatibility < compatibility.json`。回读 `/v2/compatibility.json`，和本地文件核对 SHA-256。

这时 `v0.3.0` 的用户看到的是 `v0.3.5`。更新到 `v0.3.5` 后再检查，才会看到 `v0.5.0`。每次只提供下一版，下载、跳过和安装还是由用户自己选。

| 要做什么 | 在 `$rules` 里填什么 |
| --- | --- |
| 暂停向所有人推送有问题的 `v0.4.0`，保留后续修正版 | `@{ action='block'; version='0.4.0' }` |
| 暂停给正在使用 `v0.3.0` 且接收测试版的用户推送更新 | `@{ action='pause'; channel='preview'; minVersion='0.3.0'; maxVersion='0.3.0' }` |
| 只给关闭测试版推送的用户提供过渡版 | 把上例的 `channel` 改成 `stable`，`target` 选正式版 |
| 附件已经换了名字，但装好后还是打开 `SideStage.exe` | 在 `route` 里加 `entry='SideStage.exe'`。另一个可选入口是 `Sidetto.exe` |

`channel` 看用户的订阅选择，装了 beta 之后又关掉推送就按 `stable` 处理。起止版本都算在内，同一渠道的范围不能重叠。过渡版要比范围内最后一版高。仓库改名时可以和版本清单一样指定 `-Github` 和 `-Cnb`。

每次发布会替换整份规则，最多 16 条。有几条要继续用的话，生成时一起带上。全部撤回用 `-Kind compatibility -Empty` 重新签发。客户端会在本机保留仍在有效期内的最新签名规则，下载和安装之前也会再检查一次。

**暂停推送之后，旧版还能下载吗？** `v0.3.0-beta.6` 及更早的版本读不到这份规则。新客户端如果一直没收到规则，或者上次收到的已经过期，也会按原来的方式检查更新。遇到必须下架的发行版，还要一起处理两个仓库里的附件和 `v1` 版本清单。长期过渡要在规则过期前续签。

## 安装文件清单怎么留？

[打包脚本](../windows/README.md)会在联网发行包旁边生成 `install-manifest.json`。用本次发行的公钥和安装包[核对](../windows/Test-InstallManifest.ps1)后，把清单单独传到服务器并运行 `sudo /srv/sidetto/ops/publish.sh manifest < install-manifest.json`。比如 `v0.3.0` 对应 `/v2/manifests/0.3.0.json`，回读后和原件核对。

一个版本只留一份。重复上传同一份文件没关系，重新打包后生成的新清单会被拒绝。发布后请把清单和原始安装包一起存档。个人设置、登录凭据和启动项备份都在程序目录之外。

## 怎么维护站点？

首次安装使用 `install.sh`。在单独的私有目录里核对脚本、配置、说明、公钥及两份签名空清单后执行 `sudo bash ./install.sh`。需要现有的 Nginx、Certbot 账户、续期定时器、OpenSSL、jq 和 curl。后续修改站点配置时只需在核对过的目录执行 `sudo bash ./apply-site.sh`。脚本会检查当前配置与上次保存的版本是否相同，再检查 Nginx 语法并回读两个文件。回读失败会恢复先前的配置。

原来只提供 `v1` 的站点，更新时一起带上 `publish.sh`。`apply-site.sh` 会创建 `v2` 目录并更新发布工具，原来的公钥和清单继续保留。第一次可以先发布一份签名的空规则，确认新地址也能正常回读。

本机验收可以在仓库根目录运行 `./packaging/feed/Test-ProjectFeed.ps1 -ExportFixtures artifacts/checks/feed-test`，选一个还没用过的目录。在有 Bash、jq 和 OpenSSL 的 Linux 环境里运行 `bash packaging/feed/Test-Publish.sh artifacts/checks/feed-test` 就能用刚才的样本验证发布和撤回，全程用临时目录。
