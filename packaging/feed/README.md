# Sidetto 的项目公告和版本清单

假如有个问题只影响 `v0.3.0-beta.6`，可以单独给这个版本发一条公告。用户下次打开应用时就能看到，点过「我知道了」之后，同一条公告只显示一次。公告从 `v0.3.0-beta.6` 开始提供。

## 服务器上放了什么？

`sidetto.scumaker.com` 由 Nginx 提供服务，只有 `/v1/notices.json` 和 `/v1/updates.json` 两个公开文件。用户的版本号、已读记录都留在本机。

| 位置 | 用途 |
| --- | --- |
| `/srv/sidetto/public/v1/` | 已签名的公告和版本清单，Nginx 只读 |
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

## 怎么维护站点？

首次安装使用 `install.sh`。在单独的私有目录里核对脚本、配置、说明、公钥及两份签名空清单后执行 `sudo bash ./install.sh`。需要现有的 Nginx、Certbot 账户、续期定时器、OpenSSL、jq 和 curl。后续修改站点配置时只需在核对过的目录执行 `sudo bash ./apply-site.sh`。脚本会检查当前配置与上次保存的版本是否相同，再检查 Nginx 语法并回读两个文件。回读失败会恢复先前的配置。
