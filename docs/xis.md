# 现有 XIS 框架项目结构

xis/
|-- xis/                # 框架核心 CLI 工具链(xis update release)
|-- ENGINE/             # 服务端框架核心(基于 skynet 二次封装)
|   |-- core/           # 框架核心: service/message/component/mod 封装
|   |-- booter/         # 服务器启动流程
|   |-- server/         # 游戏服骨架、启动编排
|   |-- node/           # 节点信息管理
|   |-- eps/            # endpoint-stub 组件，提供使用常规方法调用的语法来调用 service 接口
|-- NETWORK/            # 网络通信组件
|   |-- core/           # 网络基础模块(netcore)
|   |-- client/         # 网络客户端
|   |-- server/         # 网络服务器端(netserver)
|   |-- gateway/        # 游戏网关服务
|   |-- rpc/            # RPC 组件
|   |-- http/           # HTTP 服务端/客户端
|   |-- kcp/            # KCP 可靠 UDP 协议
|   |-- REGISTRY/       # 节点注册中心
|-- DATABASE/           # 数据库组件
|   |-- database/       # MySQL/SQLite/Mongo 统一支持
|   |-- orm/            # ORM 对象关系映射
|   |-- ems/            # Entity Manage System(实体管理系统)，提供缓存、自动存盘、BINLOG、数据恢复等
|   |-- mindb/          # SQLite mini 库
|   |-- REDIS/          # Redis 系列
|       |-- redicore    # Redis 核心驱动
|       |-- redicache   # Redis 缓存
|       |-- rediserver  # Redis 服务器
|   |-- migrating/      # 数据迁移
|-- protocol/           # 协议序列化与编码
|   |-- core/           # 协议基础接口/模块
|   |-- sproto/         # skynet sproto
|   |-- protobuff/      # Protobuf
|-- ranking/            # 排行榜
|   |-- ranker/         # 调表组件
|   |-- ranks/          # 排行榜服务
|
| -------------------- 顶层独立库(普通库，不依赖 skynet) --------------------
|
|-- xtd/                # 扩展标准库(序列化, Lua class 等)
|-- config/             # 配置管理
|-- datasheet/          # 配置表
|-- guid/               # 分布式唯一 ID 生成
|-- lcs/                # Lua Cache System(C)
|-- aop/                # Lua AOP 组件
|
| -------------------- 顶层组件(依赖 ENGINE/core 与 skynet) --------------------
|
|-- timer/              # 定时器组件
|-- profiler/           # 性能采样组件


# XIS 配置文件格式
```lua
-- xis.lua
-- 项目类型: project/lib
kind='project'

-- 项目名称
name='xtd'

-- 版本号
version='1.0'

-- author
author='dev6'

-- 项目依赖
dependency = {
    node = '1.0.0',
    core = '1.8.0',
    timer = '1.8.0'
}

-- 打包内容
pack = {
    { source = "source/*" },
    { source = "annotation.lua" }
}

```

# XIS CLI 命令

xis 提供了 `xis` 命令行工具，用来构建、打包、发布项目，常见命令包含以下几个：

- xis init: 将当前项目初始化为 xis 项目
- xis new: 创建一个 xis 项目
- xis update: 更新依赖
- xis release: 构建项目
- xis upload: 将构建产物发布到 xis 仓库


# XIS 服务定义与编排

在实际的游戏服务器中，会有很多不同的服务，而服务的启动顺序会有严格的要求，举例说明：  
大部分业务服务启动时都需要从数据库中加载数据来完成自身初始化，因此数据库服务必须先于业务服务启动。  
同理数据库服务必须后与业务系统停止，否则业务系统停服时的存盘功能就没法保障。  

基于上述最简单的要求在 xis 框架中引入了两个基本功能：服务定义、服务编排。

## 服务定义

通过 `service {}` 语法，来定义服务的元属性，主要的元属性包括：  
> name: 服务名字  
> auto: 是否自动启动  
> depends: 依赖的其他服务名字  

下方是定义一个 Lua 服务的样例:

```lua

-- game.agent.lua

local service = require 'engine.core.service'

local AgentService = service {
    name = 'game.Agent',
    depends = 'database.Manager',
    auto = true
}

function AgentService:init()
   -- init() 方法会被 engine>server>ServiceManager 以 Call 的形式逐个排序调用
end

function AgentService:start()
   -- start() 方法会被 engine>server>ServiceManager 以 Send 的形式瞬间调用
end

function AgentService:stop()
   -- 同 init()
end

function AgentService:shutdown()
    -- 同 start()
end

```

## 服务编排

在 `xis > ENGINE/server` 项目中，提供`bootstrap.lua`配置语法来编排不同节点需要启动的服务，样例如下:
```lua

-- 引入其他配置
include 'common.inc.component.ems'

-- 有时需要有条件的做 include
if server.ismode(modes.RUN) then
    include 'common.inc.component.rpc'
    include 'common.inc.component.tlog'
end

-- 不同模式下需要启动的服务列表

-- 常规模式
mode.run.services = {
    'game.Agent',
    'game.Alliance',
    -- 还可以覆盖默认配置
    ['game.Activity'] = {depends={'xxx'}}
}

-- 装服模式
mode.setup.services = {
    'server.Setup'
}

-- 升级模式
mode.upgrade.services = {
    'server.Upgrade'
}

-- 数据恢复模式
mode.recover.services = {
    ['game.Recover'] = { auto = true },
    ['binlog.Service'] = { auto = true }
}

```

## include 语法

`include` 语法就是专门为 `xis 组件化` 而创造的。  
一个组件化的系统，很重要的一部分就是：每个组件自己的配置能独立配置，而且能被主配置所读取。  
在`bootstrap`文件中使用 `include` 语法，就相当于把被 include 的文件中的配置，植入到了全局配置一样的功能。  

一个被 include 的文件像这样:
```lua

-- EMS 组件自身的配置
ems = {
    -- 是否开启起服保护
    protect = true,
    -- 存盘设置
    persist = {
        -- 是否脏了立即存盘
        immediate = false,
        -- 存盘间隔
        interval = 10,
        -- 每次存盘的实体数量
        batch = 20,
    },

    -- EMS BINLOG 配置
    binlog = {
        enabled = true,
        datadir = 'logs/ems/binlog',
        interval = 5,
        exclude = { minor=true, log=true }
    }
}

```

`include` 语法糖，会将被 include 的文件中的 GLOBAL 变量，设置到 config 实例中。  
因为 config 是一个 C 模块，进程内只有一份，因此多次 include 同一个文件，后者就会覆盖前者。  

## 节点的启动

每个节点都有自己的`bootstrap.lua`文件，节点在启动时会根据`service.depends`，`bootstrap`配置，
计算服务间接依赖、计算服务启动权重排序等，综合计算出所有待启动的服务列表和启动顺序， 最后由 `engine.ServiceManager` 逐个启动。  

## Service Lifecycle

在实际业务中，服务的启动比框架中定义的要更细致。  
例如：大部分服务的启动，有2个阶段： 
> init: 自身的初始化，如与自己相关的数据库数据加载。在这个过程中，不能调用其他业务服务，因为不一定其他业务服务已经启动好了。  
> start: 完成自身的启动，在这一步，服务之间就可以相互调用了，因为 init 阶段之后，各服务自己的数据已经好了。  

同样，停止的时候也有类似阶段：
> stop:自身停止，此时各服务完成停止前的工作，如落盘等  
> shutdown: 各服务退出  



# 节点配置

每个节点总会有一些配置，是线上服务器需要配的，这些配置在装服时配好，后面基本上不会动。  
在xis框架中，这个配置也是 lua 格式的，其内容大致如下：

```lua

node = {
    -- 节点名
    name = 'game1001',
    -- 节点业务 ID
    id = 1001,
    -- 节点唯一 ID
    uid = 123,
    -- 节点类型
    type = 'game',
    -- 是否开发环境
    isdev = true
}

-- 网关配置: 网关是组件，其配置可以配在 inc/gateway.lua 中
-- 但因为需要线上生成，所以基本上都会在这个配置文件中
gateway = {
    -- 网络协议
    protocol = 'TCP',
    -- 网络监听地址
    addr = '0.0.0.0:10010',
    -- 最大连接数
    capacity = 1000,
    -- nodelay 模式
    nodelay = true
}

-- 日志配置
logger = {
    impl = 'engine.logger.skynet',
    level = 'debug',
    sql = true
}

-- 数据源配置
datasource = {
    -- 主库
    main = {
        host = '127.0.0.1:3306',
        credential = 'xxx:yyy',
        database = 'game1001',
        connections = 12
    }
}

```