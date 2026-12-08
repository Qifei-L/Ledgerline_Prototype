# 调拨单（Transfer Orders）

调拨单（Transfer Order）：在两个仓库（Location）之间移库，经在途仓先发后收，或直接调拨。工具用法见 tools。

## 步骤

1. 表头：`insert_record` 表 `transfer_header`，`values`：`transfer_from_id`、`transfer_to_id`，经在途时 `in_transit_id`，否则 `direct_transfer: true`；`posting_date`。仓库之间默认的在途仓见表 `transfer_route`。
2. 行：`insert_record` 表 `transfer_line`，`key` 含 `document_id`、`line_no`；`values`：`item_id`、`quantity`；`qty_to_ship` / `qty_to_receive` 是本次发 / 收数量。
3. 下达：`run_operation` `release_transfer_document`（`key: {no}`；不改账，也先预览、确认）。
4. 过账（`key: {no}`）：
   - `transfer_post_shipment`：出库，生成已过账调拨发货，存货进在途仓；
   - `transfer_post_receipt`：入库，生成已过账调拨收货；
   - `transfer_post`：直接调拨一次完成。
   每次先预览物料分录、价值分录（存货自动过账时还有总账），用户确认后带 token 过账。
5. 查分录：用 navigate 按发货 / 收货单号查，或 `list_records` 表 `item_ledger_entry`。

调拨不产生损益：按出库物料的成本转移；之后成本调整（Adjust Cost）的差异会顺延到收货仓。
