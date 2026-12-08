# Warehouse Management (WMS: Bins, Put-away, Pick, Reservations, Physical Count & Cross-Docking)

How to operate bin-level warehouse receipts, shipments, put-aways, picks, internal movements, bin replenishment, inventory reservations, cross-docking, and per-bin physical inventory adjustments.

## Setup to Read First

- `location` (page 5703): check `bin_mandatory`, `require_receive`, `require_shipment`, `require_put_away`, `require_pick`, and `directed_put_away_and_pick`.
- `bin` (page 7302): check `zone_code`, `bin_ranking`, `block_movement` (`none`, `inbound`, `outbound`, `all`), `dedicated`, `max_cubage`, and `max_weight`.
- `bin_content` (page 7374): current per-bin stock quantities, fixed/default flags, and min/max replenishment quantities.

## Common Workflows

1. **Inbound (Receipt & Put-away)**: Create and post `whse_receipt` (from purchase order or sales return order), then create and register `whse_activity` of type `put_away` to move goods from the receiving bin to storage bins.
2. **Outbound (Pick & Shipment)**: Create `whse_shipment` (from sales order or purchase return order), create and register `whse_activity` of type `pick`, then post the warehouse shipment.
3. **Internal Movement & Replenishment**:
   - Use `whse_internal_movement` to transfer stock between bins within a location.
   - Use `whse_replenish_bins` to calculate and create movement lines from bulk/overflow bins to picking bins below minimum quantity.
4. **Inventory Reservations**: Manage item reservations via `reservation_entry` (`whse_reserve_item` / `whse_cancel_reservation`) to lock stock or expected supply against specific sales or assembly demand.
5. **Cross-Docking**: When inbound receipt matches open outbound demand, check `whse_cross_dock_opportunities` to route stock directly to the cross-dock / shipping bin.
6. **Per-Bin Physical Inventory Count**: Adjust bin discrepancies using `whse_phys_invt_adjust` (preview first, confirm with user) so both `warehouse_entry` and `item_ledger_entry` stay synchronized.
