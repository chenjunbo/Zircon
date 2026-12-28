# 用 Docker 运行 Zircon 服务端

镜像里是 `ServerCore`（控制台服务端加 Web 后台），从源码多阶段构建，不从网上下载预编译包。

## 准备

在 `docker/` 目录下准备两个文件夹：

| 宿主机 | 容器内 | 内容 |
|---|---|---|
| `docker/data/` | `/zircon/data` | 要保留的所有数据：`Database/System.db`（自己放进去）、`Users.db`（首次启动自动创建）、`Server.ini`、`Backup/`、日志、`Translations/` |
| `docker/Map/` | `/zircon/Map`（只读） | 服务端地图：碰撞层文件 `*.cmap`（推荐，见下）或客户端的 `*.map` |

服务端只需要地图的碰撞层。从客户端的 Map 目录提取一次（约 323 MB 变成 3 MB）：

```sh
docker compose build   # 生成镜像 zircon-server:latest
docker run --rm -v /客户端/Map:/src:ro -v "$PWD/Map":/zircon/Map zircon-server:latest --extract-maps /src /zircon/Map
```

不用 Docker 时：`dotnet ServerCore.dll --extract-maps <客户端 Map 目录> <输出目录>`，再把 `[System] MapPath` 指向输出目录。地图改过以后要重新提取（`.map` 比 `.cmap` 新时，服务端会读 `.map` 并在日志里提醒）。

## 启动

```sh
cd docker
ZIRCON_MASTER_PASSWORD='至少8位的私有密码' docker compose up -d --build
```

- 第一次启动时，如果 `data/Server.ini` 不存在，会自动生成一份适合容器的配置：游戏端口和 Web 后台都监听 `0.0.0.0`，地图路径 `./Map/`，并写入 `ZIRCON_MASTER_PASSWORD` 作为后台主密码。之后再改环境变量不会覆盖已有的 `Server.ini`，请在 Web 后台「服务器配置」里改。
- 浏览器打开 `http://<服务器>:7080/`，用主密码登录。**不要把 7080 端口直接暴露到公网**：用防火墙限制来源，或者放在带 HTTPS 的反向代理后面。
- 客户端连 `<服务器>:7000`。正式部署时按需在后台设置 `CheckVersion`、注册和登录开关。从容器外连接的玩家不算本机 IP，新账号需要邮件激活（配置 `[Mail]`），或者在后台「账号」里手动激活。

## 停止、更新

- `docker compose stop`：容器收到 SIGTERM，服务端会先存档再退出（compose 里给了 60 秒）。
- 更新代码后 `docker compose up -d --build`：只替换程序，`data/` 不受影响。
- **在网页后台更新**（「服务端更新」页，更新地址在 `[ServerUpdate] ServerUpdateUrl`）：下载的新版本放在 `data/Updates/next`，点「更新并重启」后服务器存档退出（退出码 75），`restart: unless-stopped` 让 Docker 重新启动容器，启动脚本把新版本装进 `data/app` 再从那里运行。因为在数据卷里，重建容器也保留；插件（`Plugin.*.dll`）会带过去。之后换了比它新的镜像（`--build` 或 `pull`），就用镜像里的程序并删掉 `data/app`。需要 `docker-compose.yml` 里的 `restart: unless-stopped` 和 `ZIRCON_UPDATE_RESTART: "1"`（自带的已经写好；改了要重新创建容器），没有的话网页上不让点。版本号在 `ServerVersion.txt`，镜像构建时写入。新版本起不来时，删掉 `data/app` 再 `docker compose restart`，就回到镜像里的版本。
- 控制台命令（`save`、`exit` 等）：`docker attach zircon`，用 Ctrl+P Ctrl+Q 退出，不要用 Ctrl+C。

## 权限

容器里用非 root 用户（uid 1654）运行。Linux 宿主机上要让它能写数据目录：

```sh
sudo chown -R 1654:1654 docker/data
```

Docker Desktop（Windows / macOS）一般不需要这一步。数据目录不可写时，容器会在启动时提示并退出。

## 已知提示

日志开头 ASP.NET 关于 DataProtection 密钥和 8080 端口的 `warn` 不影响使用：后台登录用的是服务端内存里的随机令牌，不依赖 DataProtection；监听端口由 `WebAdminPort` 决定。
