# LL-autocad · 公路横断面动态出图与 AutoCAD JS 引擎

> **真·单文件 DLL（零外部依赖） · 兼容 AutoCAD 2014–2026+ · 可停靠侧边栏 · 改线自动重算面积 · C++ 原生几何内核**

---

## 一、 安装与加载

1. 前往 Releases 下载对应版本的 **单个 `.dll` 文件**（零附属文件）：
   - **AutoCAD 2014 ～ 2024**：`LLAcad_AutoCAD2024.dll`
   - **AutoCAD 2025 / 2026+**：`LLAcad_AutoCAD2025.dll`
2. 在 AutoCAD 命令行输入 `_NETLOAD` 加载该 `.dll`。
3. 首次加载会自动在同级目录生成 `LL_CadScripts/` 文件夹，内含 `ll-cad.d.ts`（VS Code 智能提示）与示例脚本 `cad_tools.js`。

---

## 二、 内置 AutoCAD 原生命令

| 命令名 | 功能说明 |
| :--- | :--- |
| **`LL_HDM`** | 打开横断面可停靠侧边栏，直接读取 `.xlsx` 项目文件（主线/匝道）批量绘制标准施工图 |
| **`LL_RECALC`** | 框选图纸上的一个或多个横断面，一键批量重算填挖清表面积并同步更新清表线 |
| **`LL_AUTO_AREA`** | 开启/关闭「图元修改实时联动重算」（默认开启：夹点拉伸、框拉或重画地面/设计线后自动刷新面积） |
| **`LL_RELOAD`** | 修改保存 `LL_CadScripts/*.js` 后，在命令行热刷新注册新增的自定义命令 |
| **`LL_JS`** | 通用 JS 命令启动器 |
| **`LL_ZB`** | 内置示例命令：连续点击屏幕自动标注测量坐标（`X=北 Y=东`） |

## 三、 JavaScript 可调用 API 完整速查（`LL_CadScripts/*.js`）

在任意顶层函数上方添加 `// @cad_cmd 命令名` 即可自动注册为 AutoCAD 原生命令行命令（全自动事务管理，无需任何样板代码）。

### 1. 图纸绘制与屏幕交互（`LL.cad.*`）

| 方法签名 | 参数与返回值说明 |
| :--- | :--- |
| `LL.log(msg)` | 打印消息到 AutoCAD 底部命令行窗口 |
| `LL.cad.layer(name, color)` | 创建或切换图层，`color` 为 ACI 颜色号（`1`红 `2`黄 `3`绿 `4`青 `5`蓝 `7`白） |
| `LL.cad.line(x1, y1, x2, y2, layer)` | 绘制直线 |
| `LL.cad.pline(pts, layer, closed)` | 绘制多段线，`pts` 为 `[[x1,y1], [x2,y2], ...]`，`closed` 为是否闭合 |
| `LL.cad.circle(x, y, r, layer)` | 绘制圆 |
| `LL.cad.point(x, y, z, layer)` | 绘制点实体 |
| `LL.cad.text(txt, x, y, h, layer, rot, align)` | 添加单行文字（`rot` 为角度度数；`align`: `0`左下 `1`底居中 `2`右下 `4`正中心） |
| `LL.cad.pickPoint(prompt)` | 暂停脚本并在 CAD 屏幕鼠标点选，返回 `{x, y, z}`（按 `ESC` 返回 `null`） |
| `LL.cad.pickString(prompt)` | 命令行输入字符串，返回 `string` 或 `null` |
| `LL.cad.pickNumber(prompt)` | 命令行输入数字，返回 `number`（取消返回 `NaN`） |
| `LL.cad.select()` | 读取当前预选或框选图元数组，每项含 `{type, layer, ...}`（支持 `line`/`pline`/`circle`/`point`/`text`） |
| `LL.cad.zoomExtents()` | 视图缩放至全图范围（`ZOOM E`） |
| `LL.cad.cmd(command)` | 异步发送原生 AutoCAD 命令字符串（如 `"_PURGE "`） |

### 2. AutoCAD C++ 原生计算几何内核（`LL.geom.*`）

| 方法签名 | 参数与返回值说明 |
| :--- | :--- |
| `LL.geom.offset(pts, dist, closed)` | 调用原生 `GetOffsetCurves` 平行偏移，返回偏移后的多段线列表 `[[[x,y], ...]]` |
| `LL.geom.intersect(pts1, pts2, mode)` | 调用原生 `IntersectWith` 求交（`mode`: `0`实体交点 `1`延长线1 `2`延长线2 `3`双向延长），返回 `[[x,y], ...]` |
| `LL.geom.closest(pts, x, y, extend)` | 求点到多段线的垂足与里程投影，返回 `{x, y, dist, station}` |
| `LL.geom.pointAt(pts, station)` | 沿多段线距起点 `station` 处放样，返回 `{x, y, angle}`（`angle` 为切线角度度数） |
| `LL.geom.split(pts, splitPts)` | 用指定点集将多段线精确打断，返回子多段线数组 `[[[x,y], ...]]` |
| `LL.geom.boolArea(poly1, poly2, op)` | 调用原生 `Region` 布尔运算求面积（`op`: `"intersect"`交集 `"union"`并集 `"subtract"`差集） |

### 3. 工程测量工具与文件读写（`LL.survey.*` & `LL.file.*`）

| 方法签名 | 参数与返回值说明 |
| :--- | :--- |
| `LL.survey.k2str(k)` | 数字里程转桩号字符串，如 `85525.5` -> `"K85+525.50"` |
| `LL.survey.str2k(str)` | 桩号字符串解析为数字里程，如 `"K85+525.50"` -> `85525.5` |
| `LL.survey.polyArea(pts)` | 计算封闭多边形顶点数组 `[[x,y], ...]` 的几何面积 |
| `LL.survey.offsetPline(pts, offset)` | 纯直线拓扑折线平行偏移，返回 `[[x,y], ...]` |
| `LL.file.pickOpen(filter)` | 弹出 Windows 打开文件对话框，返回文件路径或 `null` |
| `LL.file.pickSave(filter)` | 弹出 Windows 保存文件对话框，返回文件路径或 `null` |
| `LL.file.readLines(path)` | 读取 UTF-8 文本/CSV 所有行，返回 `string[]` |
| `LL.file.writeText(path, content)` | 将文本内容写入指定路径文件 |

## 四、 实战 JS 脚本例子（复制进 `LL_CadScripts/*.js` 并运行 `LL_RELOAD` 即可使用）

### 例子 1：RTK / 全站仪 CSV 坐标文件一键展点成图（`LL_ZD`）

```javascript
// @cad_cmd LL_ZD 选择点名,北X,东Y,高程H格式的CSV文件一键展点
function LL_ZD() {
    var path = LL.file.pickOpen("CSV坐标文件|*.csv;*.txt|所有文件|*.*");
    if (!path) return;

    LL.cad.layer("外业展点", 1);
    LL.cad.layer("外业注记", 3);
    var lines = LL.file.readLines(path);
    var count = 0;

    for (var i = 0; i < lines.length; i++) {
        var cols = lines[i].trim().split(/[,，\s\t]+/);
        if (cols.length < 3) continue;
        var name = cols[0];
        var x = Number(cols[1]); // 测量北坐标 X
        var y = Number(cols[2]); // 测量东坐标 Y
        var h = cols.length >= 4 ? Number(cols[3]) : NaN;
        if (isNaN(x) || isNaN(y)) continue;

        // 注意：CAD 数学坐标为 (东Y, 北X)
        LL.cad.circle(y, x, 0.35, "外业展点");
        var label = isNaN(h) ? name : (name + " (H=" + h.toFixed(3) + ")");
        LL.cad.text(label, y + 0.5, x + 0.2, 1.2, "外业注记", 0, 0);
        count++;
    }
    LL.cad.zoomExtents();
    LL.log("展点完成，共导入 " + count + " 个控制点。");
}
```

### 例子 2：框选设计多段线一键提取放样坐标表并导出 CSV（`LL_TQ`）

```javascript
// @cad_cmd LL_TQ 框选设计多段线提取折点坐标并导出CSV给手簿
function LL_TQ() {
    var ents = LL.cad.select();
    var out = ["点号,北坐标X,东坐标Y"];
    var idx = 1;

    LL.cad.layer("提取编号", 2);
    for (var i = 0; i < ents.length; i++) {
        if (ents[i].type !== "pline") continue;
        var pts = ents[i].pts;
        for (var j = 0; j < pts.length; j++) {
            var cadX = pts[j][0], cadY = pts[j][1];
            var pName = "P" + idx++;
            LL.cad.circle(cadX, cadY, 0.3, "提取编号");
            LL.cad.text(pName, cadX + 0.4, cadY + 0.4, 1.5, "提取编号", 0, 0);
            out.push(pName + "," + cadY.toFixed(3) + "," + cadX.toFixed(3));
        }
    }
    if (out.length <= 1) { LL.log("未选中多段线！"); return; }

    var savePath = LL.file.pickSave("CSV放样表|*.csv");
    if (savePath) {
        LL.file.writeText(savePath, out.join("\(\r\\)n"));
        LL.log("已导出 " + (out.length - 1) + " 个放样点至: " + savePath);
    }
}
```

### 例子 3：调用 AutoCAD 原生几何内核做平行偏移、求交与沿线放样（`LL_GEOM_DEMO`）

```javascript
// @cad_cmd LL_GEOM_DEMO 演示C++原生几何内核(偏移/求交/沿线放样)
function LL_GEOM_DEMO() {
    var baseLine = [[0, 100], [20, 102.5], [45, 101.0], [70, 104.2]];
    var cutLine  = [[10, 98], [55, 105]];

    // 1. 原生 GetOffsetCurves 向下平行偏移 1.5m
    var offPts = LL.geom.offset(baseLine, -1.5, false)[0];
    LL.cad.pline(baseLine, "基准线", false);
    LL.cad.pline(offPts, "偏移线", false);

    // 2. 原生 IntersectWith 精确求交
    var hits = LL.geom.intersect(baseLine, cutLine, 0);
    for (var i = 0; i < hits.length; i++) {
        LL.cad.circle(hits[i][0], hits[i][1], 0.5, "交点");
    }

    // 3. 沿基准线每 10m 自动放样标桩与切线角度
    for (var s = 0; s <= 60; s += 10) {
        var p = LL.geom.pointAt(baseLine, s);
        LL.cad.text("+" + s + "m", p.x, p.y + 0.6, 0.8, "里程标桩", p.angle, 1);
    }
    LL.cad.zoomExtents();
}
```
