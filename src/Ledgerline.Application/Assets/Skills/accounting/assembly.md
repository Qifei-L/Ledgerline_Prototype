# Assembly Management (BOM, Assembly Orders & Posted Assembly Orders)

How to define Bills of Materials (BOM) for kit/assembled items, create and post Assembly Orders, consume component inventory, and roll up component costs into the finished item.

## Tables & Pages

- `bom_component` (page 36, Assembly BOM): parent `parent_item_id`, component `type` (`item` or `resource`), `ref_id`, `quantity_per`, and `unit_of_measure_id`.
- `assembly_header` (page 900, Assembly Orders): draft assembly orders showing the parent item, `quantity`, `location_id`, `posting_date`. The component lines are created by `assembly_refresh_lines` and are not served as a table by the resource tools (no line part on the page).
- `posted_assembly_header` (page 910, Posted Assembly Orders): immutable record of posted assemblies (its lines are likewise not served).

## Common Workflows

1. **Define a BOM**: Insert component rows into `bom_component` for the parent item (check `item` card first).
2. **Create an Assembly Order**: Insert into `assembly_header` with `item_id`, `quantity`, `location_id`, and `posting_date`, then run `assembly_refresh_lines` to expand BOM components scaled by `quantity`.
3. **Post the Assembly Order**: Run `assembly_post` (always preview first and ask the user to confirm). Posting consumes component stock (FIFO/Average cost), rolls up total component + resource cost into the finished item's `AssemblyOutput` item ledger entry, and writes the posted assembly header and lines and G/L entries.
