#!/usr/bin/env node
/**
 * NTT REVIT AI - Standalone Revit 2025 MCP Bridge Server (ntt-revit-bridge)
 * Cầu nối trực tiếp Antigravity AI <-> TaiRevitAddin (HTTP Port 5006).
 * Tương đồng kiến trúc với ntt-cad-bridge (AutoCAD), zero npm dependencies.
 */
"use strict";

const http = require("http");
const readline = require("readline");

const PROTOCOL_VERSION = "2024-11-05";
const SERVER_INFO = { name: "ntt-revit-bridge", version: "1.0.0" };
const REVIT_HOST = "127.0.0.1";
const REVIT_PORT = parseInt(process.env.NTT_REVIT_PORT || "5006", 10);
const TIMEOUT_MS = 60000;

function sendJson(obj) {
  process.stdout.write(JSON.stringify(obj) + "\n");
}

function httpRequest(method, urlPath, bodyObj) {
  return new Promise((resolve) => {
    const payload = bodyObj ? JSON.stringify(bodyObj) : null;
    const headers = {};
    if (payload) {
      headers["Content-Type"] = "application/json; charset=utf-8";
      headers["Content-Length"] = Buffer.byteLength(payload);
    }

    const req = http.request(
      {
        hostname: REVIT_HOST,
        port: REVIT_PORT,
        path: urlPath,
        method,
        headers,
        timeout: TIMEOUT_MS,
      },
      (res) => {
        let data = "";
        res.on("data", (chunk) => (data += chunk));
        res.on("end", () => {
          try {
            resolve(JSON.parse(data));
          } catch (e) {
            resolve({ success: res.statusCode < 400, raw: data });
          }
        });
      }
    );

    req.on("timeout", () => {
      req.destroy();
      resolve({
        success: false,
        error: `Timeout ${TIMEOUT_MS / 1000}s khi chờ TaiRevitAddin trên cổng ${REVIT_PORT}.`,
      });
    });

    req.on("error", (err) => {
      resolve({
        success: false,
        error: `Không thể kết nối tới TaiRevitAddin tại http://${REVIT_HOST}:${REVIT_PORT}${urlPath}. Hãy đảm bảo Autodesk Revit 2025 đang mở và đã nạp Add-in NTT REVIT AI (TaiRevitAddin). Chi tiết: ${err.message}`,
      });
    });

    if (payload) req.write(payload);
    req.end();
  });
}

const TOOLS = [
  {
    name: "revit_activate_server",
    description: "Kích hoạt / mở khóa quyền điều khiển của NTT Revit AI Bridge (Port 5006).",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "revit_deactivate_server",
    description: "Tạm khóa quyền điều khiển AI Bridge trên Revit để đảm bảo an toàn.",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "revit_get_status",
    description: "Kiểm tra trạng thái kết nối của TaiRevitAddin (Port 5006, trạng thái khóa, số lần Hot-Reload, dự án gần nhất).",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "revit_hot_reload",
    description: "Hot-Reload nóng toàn bộ bộ công cụ & Thanh Bên NTT REVIT AI từ TaiRevitCore.dll mà KHÔNG cần tắt Revit.",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "revit_get_project_info",
    description: "Đọc thông tin tổng quan dự án Revit đang mở: Tên file, View hiện hành, danh sách Level (cao độ mm), số Grid và thống kê số lượng đối tượng theo Category.",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "revit_get_selection",
    description: "Đọc toàn bộ thông tin, tọa độ (mm) và Parameters của các đối tượng đang được người dùng chọn (highlight) trên màn hình Revit.",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "revit_query_elements",
    description: "Quét và tìm kiếm đối tượng trên bản vẽ Revit theo Category, Level, từ khóa hoặc chỉ trong View hiện hành.",
    inputSchema: {
      type: "object",
      properties: {
        category: { type: "string", description: "VD: Cable Trays, Conduits, Ducts, Pipes, Lighting Fixtures, Electrical Equipment, Walls..." },
        level_name: { type: "string" },
        search: { type: "string" },
        active_view_only: { type: "boolean", default: false },
        include_params: { type: "boolean", default: false },
        limit: { type: "integer", default: 100 },
      },
    },
  },
  {
    name: "revit_get_element_details",
    description: "Đọc chi tiết toàn bộ Parameters và tọa độ (mm) của 1 hoặc nhiều Element ID.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
      },
    },
  },
  {
    name: "revit_list_types",
    description: "Liệt kê các Family Types / System Types đang có trong dự án Revit theo Category hoặc từ khóa.",
    inputSchema: {
      type: "object",
      properties: {
        category: { type: "string" },
        search: { type: "string" },
        limit: { type: "integer", default: 150 },
      },
    },
  },
  {
    name: "revit_draw_cable_tray",
    description: "Vẽ trực tiếp tuyến Thang/Máng cáp 3D theo chuỗi tọa độ mm và tự động nối Co tại góc gấp.",
    inputSchema: {
      type: "object",
      properties: {
        points_mm: { type: "array", description: "Mảng tọa độ [[x,y], ...] hoặc [[x,y,z], ...] tính bằng mm" },
        start_mm: { type: "array", items: { type: "number" } },
        end_mm: { type: "array", items: { type: "number" } },
        width_mm: { type: "number", default: 300 },
        height_mm: { type: "number", default: 100 },
        elevation_mm: { type: "number", default: 3000 },
        type_name: { type: "string" },
        level_name: { type: "string" },
        service_type: { type: "string" },
        auto_connect: { type: "boolean", default: true },
      },
    },
  },
  {
    name: "revit_draw_conduit",
    description: "Vẽ trực tiếp tuyến Ống điện 3D (uPVC/EMT/IMC/RMC/HDPE) theo tọa độ mm và tự động nối Co.",
    inputSchema: {
      type: "object",
      properties: {
        points_mm: { type: "array" },
        start_mm: { type: "array", items: { type: "number" } },
        end_mm: { type: "array", items: { type: "number" } },
        diameter_mm: { type: "number", default: 25 },
        elevation_mm: { type: "number", default: 2900 },
        type_name: { type: "string" },
        level_name: { type: "string" },
        auto_connect: { type: "boolean", default: true },
      },
    },
  },
  {
    name: "revit_draw_duct",
    description: "Vẽ trực tiếp tuyến Ống gió HVAC 3D (chữ nhật hoặc tròn) theo tọa độ mm và tự động nối Co.",
    inputSchema: {
      type: "object",
      properties: {
        points_mm: { type: "array" },
        start_mm: { type: "array", items: { type: "number" } },
        end_mm: { type: "array", items: { type: "number" } },
        width_mm: { type: "number", default: 400 },
        height_mm: { type: "number", default: 250 },
        diameter_mm: { type: "number", default: 0 },
        elevation_mm: { type: "number", default: 3200 },
        type_name: { type: "string" },
        system_type: { type: "string" },
        level_name: { type: "string" },
        auto_connect: { type: "boolean", default: true },
      },
    },
  },
  {
    name: "revit_draw_pipe",
    description: "Vẽ trực tiếp tuyến Ống nước / PCCC 3D theo tọa độ mm và tự động nối Co.",
    inputSchema: {
      type: "object",
      properties: {
        points_mm: { type: "array" },
        start_mm: { type: "array", items: { type: "number" } },
        end_mm: { type: "array", items: { type: "number" } },
        diameter_mm: { type: "number", default: 50 },
        elevation_mm: { type: "number", default: 3100 },
        type_name: { type: "string" },
        system_type: { type: "string" },
        level_name: { type: "string" },
        auto_connect: { type: "boolean", default: true },
      },
    },
  },
  {
    name: "revit_place_family",
    description: "Đặt 1 hoặc nhiều Family thiết bị/phụ kiện (Đèn, Ổ cắm, Tủ điện, Giá treo, PullBox, Đầu phun, Miệng gió...) tại tọa độ mm.",
    inputSchema: {
      type: "object",
      properties: {
        family_name: { type: "string" },
        type_name: { type: "string" },
        type_id: { type: "integer" },
        points_mm: { type: "array" },
        x_mm: { type: "number" },
        y_mm: { type: "number" },
        elevation_mm: { type: "number", default: 0 },
        rotation_deg: { type: "number", default: 0 },
        level_name: { type: "string" },
      },
    },
  },
  {
    name: "revit_connect_mep",
    description: "Tự động đấu nối 2 đối tượng MEP bằng Co (Elbow) hoặc 3 đối tượng bằng Tê (Tee).",
    inputSchema: {
      type: "object",
      properties: {
        element_ids: { type: "array", items: { type: "integer" } },
      },
      required: ["element_ids"],
    },
  },
  {
    name: "revit_select_elements",
    description: "Chọn (highlight) và phóng màn hình tới các Element ID trên giao diện Revit.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
        zoom: { type: "boolean", default: true },
      },
    },
  },
  {
    name: "revit_set_parameter",
    description: "Sửa hàng loạt 1 Parameter (chiều dài truyền mm, góc truyền độ) cho các Element ID hoặc đối tượng đang chọn.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
        param_name: { type: "string" },
        value: {},
      },
      required: ["param_name", "value"],
    },
  },
  {
    name: "revit_move_rotate_copy",
    description: "Dời (move), Sao chép (copy) theo dx_mm/dy_mm/dz_mm hoặc Xoay (rotate) theo angle_deg cho các đối tượng.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
        mode: { type: "string", enum: ["move", "copy", "rotate"], default: "move" },
        dx_mm: { type: "number", default: 0 },
        dy_mm: { type: "number", default: 0 },
        dz_mm: { type: "number", default: 0 },
        angle_deg: { type: "number", default: 0 },
      },
    },
  },
  {
    name: "revit_set_elevation",
    description: "Đổi cao độ (elevation_mm) hàng loạt cho các đối tượng MEP hoặc đối tượng đang chọn.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
        elevation_mm: { type: "number" },
      },
      required: ["elevation_mm"],
    },
  },
  {
    name: "revit_change_type",
    description: "Đổi Family Type hàng loạt theo type_id hoặc type_name cho các đối tượng.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
        type_id: { type: "integer" },
        type_name: { type: "string" },
      },
    },
  },
  {
    name: "revit_avoid_clash",
    description: "Tự động cắt và bẻ né va chạm góc 45° lên/xuống cho các tuyến Ống/Máng cáp.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
        offset_mm: { type: "number", default: 350 },
        span_mm: { type: "number", default: 1200 },
        go_up: { type: "boolean", default: true },
      },
    },
  },
  {
    name: "revit_delete_elements",
    description: "Xóa các Element ID chỉ định (hoặc đối tượng đang chọn) trong 1 Transaction có thể Undo.",
    inputSchema: {
      type: "object",
      properties: {
        element_id: { type: "integer" },
        element_ids: { type: "array", items: { type: "integer" } },
      },
    },
  },
  {
    name: "revit_auto_tag_view",
    description: "Tự động gắn Tag hàng loạt cho toàn bộ đối tượng chưa có Tag theo Category trong View 2D hiện hành.",
    inputSchema: {
      type: "object",
      properties: {
        category: { type: "string", default: "Cable Trays" },
        add_leader: { type: "boolean", default: false },
        offset_mm: { type: "number", default: 300 },
      },
    },
  },
  {
    name: "revit_create_view_or_sheet",
    description: "Tạo mới View (floor_plan, ceiling_plan, 3d) hoặc Bản vẽ Sheet mới trong dự án Revit.",
    inputSchema: {
      type: "object",
      properties: {
        kind: { type: "string", enum: ["floor_plan", "ceiling_plan", "3d", "sheet"], default: "floor_plan" },
        name: { type: "string" },
        level_name: { type: "string" },
        sheet_number: { type: "string" },
      },
    },
  },
  {
    name: "revit_export_boq",
    description: "Quét toàn bộ mô hình MEP và xuất Bảng Bóc Tách Khối Lượng (BOQ) chuẩn UTF-8 ra file CSV mở thẳng Excel.",
    inputSchema: {
      type: "object",
      properties: {
        output_path: { type: "string" },
        category: { type: "string" },
      },
    },
  },
];

async function handleToolCall(name, args) {
  if (name === "revit_activate_server") {
    return await httpRequest("POST", "/activate", {});
  }
  if (name === "revit_deactivate_server") {
    return await httpRequest("POST", "/deactivate", {});
  }
  if (name === "revit_get_status") {
    return await httpRequest("GET", "/status", null);
  }
  if (name === "revit_hot_reload") {
    return await httpRequest("POST", "/hotreload", {});
  }
  const action = name.startsWith("revit_") ? name.slice("revit_".length) : name;
  return await httpRequest("POST", "/action", { action, args: args || {} });
}

const rl = readline.createInterface({ input: process.stdin, output: process.stdout, terminal: false });

rl.on("line", async (line) => {
  const trimmed = line.trim();
  if (!trimmed) return;
  let req;
  try {
    req = JSON.parse(trimmed);
  } catch {
    return;
  }

  const { id, method, params } = req;

  if (method === "initialize") {
    sendJson({
      jsonrpc: "2.0",
      id,
      result: {
        protocolVersion: PROTOCOL_VERSION,
        capabilities: { tools: {} },
        serverInfo: SERVER_INFO,
      },
    });
    return;
  }

  if (method === "notifications/initialized") return;

  if (method === "tools/list") {
    sendJson({ jsonrpc: "2.0", id, result: { tools: TOOLS } });
    return;
  }

  if (method === "tools/call") {
    const toolName = params?.name || "";
    const toolArgs = params?.arguments || {};
    const res = await handleToolCall(toolName, toolArgs);
    sendJson({
      jsonrpc: "2.0",
      id,
      result: {
        content: [{ type: "text", text: JSON.stringify(res, null, 2) }],
        isError: res && res.success === false,
      },
    });
    return;
  }

  if (id !== undefined) {
    sendJson({ jsonrpc: "2.0", id, result: {} });
  }
});
