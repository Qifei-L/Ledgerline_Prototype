import { useState, type ReactNode } from "react";
import { useNavigate, useParams } from "react-router-dom";
import {
  Breadcrumbs,
  BreadcrumbsItem,
  Button,
  CheckBox,
  ComboBox,
  ComboBoxItem,
  DatePicker,
  FlexBox,
  Form,
  FormGroup,
  FormItem,
  Input,
  Label,
  Link,
  ObjectPage,
  ObjectPageHeader,
  ObjectPageSection,
  ObjectPageTitle,
  ObjectStatus,
  Option,
  Panel,
  Select,
  Switch,
  Tab,
  TabContainer,
  Table,
  TableCell,
  TableHeaderCell,
  TableHeaderRow,
  TableRow,
  TableSelectionMulti,
  Text,
  Title,
  Toast,
  Toolbar,
  ToolbarButton,
  ToolbarSpacer,
} from "@ui5/webcomponents-react";
import { ActionTabs, Amount, Fact, Facts, type Act, type ActGroup, type ActMenu } from "./parts";
import "@ui5/webcomponents-icons/dist/share-2.js";
import "@ui5/webcomponents-icons/dist/add.js";
import "@ui5/webcomponents-icons/dist/action.js";
import "@ui5/webcomponents-icons/dist/full-screen.js";
import "@ui5/webcomponents-icons/dist/exit-full-screen.js";
import "@ui5/webcomponents-icons/dist/hint.js";
import "@ui5/webcomponents-icons/dist/slim-arrow-down.js";
import "@ui5/webcomponents-icons/dist/accept.js";
import "@ui5/webcomponents-icons/dist/copy.js";
import "@ui5/webcomponents-icons/dist/print.js";
import "@ui5/webcomponents-icons/dist/email.js";
import "@ui5/webcomponents-icons/dist/document-text.js";
import "@ui5/webcomponents-icons/dist/customer.js";
import "@ui5/webcomponents-icons/dist/bar-chart.js";
import "@ui5/webcomponents-icons/dist/paper-plane.js";
import "@ui5/webcomponents-icons/dist/cancel.js";
import "@ui5/webcomponents-icons/dist/ai.js";
import "@ui5/webcomponents-icons/dist/attachment.js";

const POST: Act = { text: "Post", icon: "accept" };
const COPY: Act = { text: "Copy Document…", icon: "copy" };
const DRAFT: Act = { text: "Draft Invoice", icon: "print" };
const GROUPS: ActGroup[] = [
  { label: "Home", actions: [POST, COPY, DRAFT] },
  { label: "Posting", actions: [POST, { text: "Test Report", icon: "document-text" }] },
  { label: "Prepare", actions: [COPY, { text: "Calculate Invoice Discount" }, { text: "Get Price" }] },
  { label: "Print/Send", actions: [DRAFT, { text: "Send by Email", icon: "email" }, { text: "Attach as PDF", icon: "document-text" }] },
  {
    label: "Request Approval",
    actions: [
      { text: "Send Approval Request", icon: "paper-plane" },
      { text: "Cancel Approval Request", icon: "cancel" },
    ],
  },
  {
    label: "Invoice",
    actions: [
      { text: "Customer", icon: "customer" },
      { text: "Statistics", icon: "bar-chart" },
      { text: "Dimensions", disabled: true },
    ],
  },
];
const MENUS: ActMenu[] = [
  {
    label: "Actions",
    groups: [
      { label: "Posting", actions: [POST, { text: "Preview Posting" }, { text: "Test Report" }] },
      {
        label: "Functions",
        actions: [COPY, { text: "Calculate Invoice Discount" }, { text: "Get Price" }, { text: "Move Negative Lines" }],
      },
      { label: "Request Approval", actions: GROUPS[4].actions },
      { label: "Print/Send", actions: GROUPS[3].actions },
    ],
  },
  {
    label: "Related",
    groups: [{ label: "Invoice", actions: [...GROUPS[5].actions, { text: "Approvals" }] }],
  },
  { label: "Automate", disabled: true, groups: [] },
];

const HEADER_ICONS = [
  { icon: "share-2", text: "Share" },
  { icon: "add", text: "New" },
  { icon: "delete", text: "Delete" },
  { icon: "ai", text: "Copilot" },
  { icon: "action", text: "Open in new window" },
  { icon: "full-screen", text: "Collapse the page" },
];

const LINES = [
  {
    type: "Item",
    no: "BEER-01",
    description: "Craft beer case",
    location: "MAIN",
    qty: "40",
    unit: "CASE",
    price: "20.00",
    disc: "0",
    vat: "VAT10",
    amount: "800.00",
  },
  {
    type: "Item",
    no: "GEN-10",
    description: "Diesel generator 10kVA",
    location: "MAIN",
    qty: "2",
    unit: "PCS",
    price: "2,500.00",
    disc: "0",
    vat: "VAT10",
    amount: "5,000.00",
  },
  {
    type: "G/L Account",
    no: "600201",
    description: "Delivery charge",
    location: "",
    qty: "1",
    unit: "",
    price: "50.00",
    disc: "0",
    vat: "VAT10",
    amount: "50.00",
  },
];

function Field(p: { label: string; required?: boolean; children: ReactNode }) {
  return (
    <FormItem
      labelContent={
        <Label showColon required={p.required}>
          {p.label}
        </Label>
      }
    >
      {p.children}
    </FormItem>
  );
}

function Pick(p: { label: string; options: string[]; value?: string }) {
  return (
    <Select accessibleName={p.label}>
      {p.options.map((o) => (
        <Option key={o} selected={o === p.value}>
          {o}
        </Option>
      ))}
    </Select>
  );
}

export default function SalesInvoiceFrame() {
  const [factbox, setFactbox] = useState(true);
  const [focus, setFocus] = useState(false);
  const [more, setMore] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const tell = (what: string) => setNotice(`${what}: page preview only, not connected yet.`);

  return (
    <>
      <ObjectPage
        mode="Default"
        hidePinButton
        style={{ height: "100%" }}
        titleArea={
          <ObjectPageTitle
            breadcrumbs={
              <Breadcrumbs
                onItemClick={(e) =>
                  e.detail.item.textContent === "Sales Invoices" ? navigate(`/v2/b/${book}/mock/sales-invoices`) : undefined
                }
              >
                <BreadcrumbsItem>Sales Invoices</BreadcrumbsItem>
                <BreadcrumbsItem>1007</BreadcrumbsItem>
              </Breadcrumbs>
            }
            header={<Title level="H2">1007 · Customer One</Title>}
            subHeader={<Label>Saved</Label>}
            actionsBar={
              <Toolbar design="Transparent">
                {HEADER_ICONS.map((b) => (
                  <ToolbarButton
                    key={b.icon}
                    design="Transparent"
                    icon={b.icon}
                    tooltip={b.text}
                    accessibleName={b.text}
                    onClick={() => tell(b.text)}
                  />
                ))}
              </Toolbar>
            }
          >
            <ObjectStatus inverted state="Information">
              Open
            </ObjectStatus>
          </ObjectPageTitle>
        }
        headerArea={
          <ObjectPageHeader>
            <ActionTabs id="frame" groups={GROUPS} menus={MENUS} factbox={factbox} onFactbox={setFactbox} onAction={tell} />
          </ObjectPageHeader>
        }
      >
        <ObjectPageSection id="invoice" titleText="Sales Invoice" hideTitleText>
          <FlexBox alignItems="Start" style={{ gap: "1rem" }}>
            <FlexBox direction="Column" style={{ flex: "1 1 0", minWidth: 0, gap: "1rem" }}>
              {focus ? null : (
                <>
                  <Panel headerText="General">
                    <Form layout="S1 M2 L2 XL2" labelSpan="S12 M5 L5 XL5">
                      <FormGroup>
                        <Field label="No." required>
                          <Input accessibleName="No." value="1007" />
                        </Field>
                        <Field label="Customer Name" required>
                          <ComboBox accessibleName="Customer Name" value="Customer One">
                            <ComboBoxItem text="Customer One" additionalText="C-ONE" />
                            <ComboBoxItem text="Mekong Traders" additionalText="C-TWO" />
                          </ComboBox>
                        </Field>
                        <Field label="Posting Description">
                          <Input accessibleName="Posting Description" placeholder="A/R Invoice - C-ONE" />
                        </Field>
                        <Field label="Phone No.">
                          <Input accessibleName="Phone No." value="+855 23 000 111" />
                        </Field>
                        <Field label="Email">
                          <Input accessibleName="Email" value="ap@customer-one.example" />
                        </Field>
                        <Field label="Contact">
                          <Input accessibleName="Contact" />
                        </Field>
                        <Field label="Your Reference">
                          <Input accessibleName="Your Reference" />
                        </Field>
                      </FormGroup>
                      <FormGroup>
                        <Field label="Document Date">
                          <DatePicker accessibleName="Document Date" formatPattern="yyyy-MM-dd" value="2026-12-16" />
                        </Field>
                        <Field label="Posting Date" required>
                          <DatePicker accessibleName="Posting Date" formatPattern="yyyy-MM-dd" value="2026-12-16" />
                        </Field>
                        <Field label="VAT Date">
                          <DatePicker accessibleName="VAT Date" formatPattern="yyyy-MM-dd" value="2026-12-16" />
                        </Field>
                        <Field label="Due Date" required>
                          <DatePicker accessibleName="Due Date" formatPattern="yyyy-MM-dd" value="2027-01-15" />
                        </Field>
                        <Field label="External Document No.">
                          <Input accessibleName="External Document No." />
                        </Field>
                      </FormGroup>
                    </Form>
                  </Panel>
                  <Panel headerText="Invoice Details">
                    <Form layout="S1 M2 L2 XL2" labelSpan="S12 M5 L5 XL5">
                      <FormGroup>
                        <Field label="Currency Code">
                          <Pick label="Currency Code" options={["USD", "KHR"]} value="USD" />
                        </Field>
                        <Field label="Prices Including VAT">
                          <Switch accessibleName="Prices Including VAT" />
                        </Field>
                        <Field label="VAT Bus. Posting Group">
                          <Pick label="VAT Bus. Posting Group" options={["(from customer card)", "DOMESTIC", "EXPORT"]} />
                        </Field>
                        <Field label="Payment Terms Code">
                          <Pick
                            label="Payment Terms Code"
                            options={["(from customer card)", "NET15 · Net 15 Days", "NET30 · Net 30 Days"]}
                          />
                        </Field>
                        <Field label="Payment Method Code">
                          <Pick label="Payment Method Code" options={["(from customer card)", "BANK · Bank transfer", "CASH · Cash"]} />
                        </Field>
                      </FormGroup>
                      <FormGroup>
                        <Field label="Customer Posting Group">
                          <Pick label="Customer Posting Group" options={["(from customer card: DOMESTIC)", "DOMESTIC", "FOREIGN"]} />
                        </Field>
                        <Field label="Receivables Account">
                          <Text>1122 · Accounts Receivable</Text>
                        </Field>
                        <Field label="Reason Code">
                          <Pick label="Reason Code" options={["(none)", "RETURN · Return", "PRICE · Price adjustment"]} />
                        </Field>
                        <Field label="Exchange Rate (KHR)">
                          <Input accessibleName="Exchange Rate (KHR)" value="4072" style={{ textAlign: "end" }} />
                        </Field>
                      </FormGroup>
                    </Form>
                  </Panel>
                  <Panel headerText="Shipping and Billing" collapsed>
                    <Form layout="S1 M2 L2 XL2" labelSpan="S12 M5 L5 XL5">
                      <FormGroup>
                        <Field label="Bill-to Customer">
                          <ComboBox accessibleName="Bill-to Customer" placeholder="Same as customer">
                            <ComboBoxItem text="Mekong Traders" additionalText="C-TWO" />
                          </ComboBox>
                        </Field>
                      </FormGroup>
                      <FormGroup>
                        <Field label="Shipment Date">
                          <DatePicker accessibleName="Shipment Date" formatPattern="yyyy-MM-dd" />
                        </Field>
                        <Field label="Shipping Agent Code">
                          <Pick label="Shipping Agent Code" options={["(none)", "DHL · DHL Express"]} />
                        </Field>
                        <Field label="Shipping Agent Service">
                          <Pick label="Shipping Agent Service" options={["(none)", "EXP · Express"]} />
                        </Field>
                      </FormGroup>
                    </Form>
                  </Panel>
                </>
              )}

              <Panel
                fixed
                header={
                  <Toolbar design="Transparent" style={{ borderBottom: "none" }}>
                    <Title level="H4">Lines</Title>
                    <ToolbarButton design="Transparent" text="Manage" endIcon="slim-arrow-down" onClick={() => tell("Manage")} />
                    <ToolbarButton design="Transparent" text="Line" endIcon="slim-arrow-down" onClick={() => tell("Line")} />
                    <ToolbarSpacer />
                    <ToolbarButton design="Transparent" text={more ? "Fewer Columns" : "More Columns"} onClick={() => setMore(!more)} />
                    <ToolbarButton
                      design="Transparent"
                      icon={focus ? "exit-full-screen" : "full-screen"}
                      tooltip={focus ? "Exit focus mode" : "Focus mode"}
                      accessibleName={focus ? "Exit focus mode" : "Focus mode"}
                      onClick={() => setFocus(!focus)}
                    />
                  </Toolbar>
                }
              >
                <Table
                  accessibleName="Lines"
                  features={<TableSelectionMulti />}
                  headerRow={
                    <TableHeaderRow sticky>
                      <TableHeaderCell width="6rem">Type</TableHeaderCell>
                      <TableHeaderCell width="6rem">No.</TableHeaderCell>
                      <TableHeaderCell minWidth="10rem">Description</TableHeaderCell>
                      <TableHeaderCell width="5rem">Location</TableHeaderCell>
                      <TableHeaderCell width="4rem" horizontalAlign="End">
                        Qty
                      </TableHeaderCell>
                      <TableHeaderCell width="4rem">Unit</TableHeaderCell>
                      <TableHeaderCell width="7rem" horizontalAlign="End">
                        Unit Price
                      </TableHeaderCell>
                      <TableHeaderCell width="5rem" horizontalAlign="End">
                        Disc. %
                      </TableHeaderCell>
                      <TableHeaderCell width="4.5rem">VAT</TableHeaderCell>
                      {more ? <TableHeaderCell width="5rem">WHT</TableHeaderCell> : null}
                      {more ? <TableHeaderCell width="5rem">Inv. Disc.</TableHeaderCell> : null}
                      <TableHeaderCell width="7rem" horizontalAlign="End">
                        Amount
                      </TableHeaderCell>
                    </TableHeaderRow>
                  }
                >
                  {LINES.map((l, i) => (
                    <TableRow key={i} rowKey={String(i)}>
                      <TableCell>
                        <Text>{l.type}</Text>
                      </TableCell>
                      <TableCell>
                        <Link>{l.no}</Link>
                      </TableCell>
                      <TableCell>
                        <Text>{l.description}</Text>
                      </TableCell>
                      <TableCell>
                        <Text>{l.location}</Text>
                      </TableCell>
                      <TableCell horizontalAlign="End">
                        <Text>{l.qty}</Text>
                      </TableCell>
                      <TableCell>
                        <Text>{l.unit}</Text>
                      </TableCell>
                      <TableCell horizontalAlign="End">
                        <Text>{l.price}</Text>
                      </TableCell>
                      <TableCell horizontalAlign="End">
                        <Text>{l.disc}</Text>
                      </TableCell>
                      <TableCell>
                        <Text>{l.vat}</Text>
                      </TableCell>
                      {more ? (
                        <TableCell>
                          <Text />
                        </TableCell>
                      ) : null}
                      {more ? (
                        <TableCell>
                          <CheckBox accessibleName="Allow Invoice Discount" checked />
                        </TableCell>
                      ) : null}
                      <TableCell horizontalAlign="End">
                        <Text>{l.amount}</Text>
                      </TableCell>
                    </TableRow>
                  ))}
                </Table>
                <Form layout="S1 M2 L2 XL2" labelSpan="S12 M6 L6 XL6" style={{ paddingBottom: "1rem" }}>
                  <FormGroup>
                    <Field label="Subtotal Excl. VAT (USD)">
                      <Amount>5,850.00</Amount>
                    </Field>
                    <Field label="Inv. Discount Amount (USD)">
                      <Input accessibleName="Inv. Discount Amount" value="0.00" style={{ textAlign: "end" }} />
                    </Field>
                    <Field label="Invoice Discount %">
                      <Input accessibleName="Invoice Discount %" value="0" style={{ textAlign: "end" }} />
                    </Field>
                  </FormGroup>
                  <FormGroup>
                    <Field label="Total Excl. VAT (USD)">
                      <Amount>5,850.00</Amount>
                    </Field>
                    <Field label="Total VAT (USD)">
                      <Amount>585.00</Amount>
                    </Field>
                    <Field label="Total Incl. VAT (USD)">
                      <Amount strong>6,435.00</Amount>
                    </Field>
                    <Field label="Total Incl. VAT (KHR)">
                      <Amount>26,203,320.00</Amount>
                    </Field>
                  </FormGroup>
                </Form>
              </Panel>
            </FlexBox>

            {factbox && !focus ? (
              <FlexBox direction="Column" style={{ flex: "0 0 20rem", minWidth: 0 }}>
                <TabContainer headerBackgroundDesign="Transparent" contentBackgroundDesign="Transparent">
                  <Tab text="Details" selected>
                    <FlexBox direction="Column" style={{ gap: "1rem" }}>
                      <Panel headerText="Document Check">
                        <ObjectStatus state="Positive">Issues Total: 0</ObjectStatus>
                      </Panel>
                      <Panel headerText="Customer Details">
                        <Facts>
                          <Fact label="Customer No.">
                            <Link>C-ONE</Link>
                          </Fact>
                          <Fact label="Name">Customer One</Fact>
                          <Fact label="Phone No.">+855 23 000 111</Fact>
                          <Fact label="Email">ap@customer-one.example</Fact>
                          <Fact label="VAT Reg. No.">K001-901234567</Fact>
                        </Facts>
                      </Panel>
                      <Panel headerText="Customer Statistics">
                        <Facts>
                          <Fact label="Balance (LCY)">
                            <Link>1,250.00</Link>
                          </Fact>
                          <Fact label="Balance Due (LCY)">
                            <ObjectStatus state="Negative">300.00</ObjectStatus>
                          </Fact>
                          <Fact label="Credit Limit (LCY)">10,000.00</Fact>
                          <Fact label="Total (LCY)">7,685.00</Fact>
                        </Facts>
                      </Panel>
                      <Panel headerText="Sell-to Customer Sales History" collapsed>
                        <Facts>
                          <Fact label="Quotes">
                            <Link>0</Link>
                          </Fact>
                          <Fact label="Orders">
                            <Link>1</Link>
                          </Fact>
                          <Fact label="Invoices">
                            <Link>2</Link>
                          </Fact>
                          <Fact label="Posted Invoices">
                            <Link>5</Link>
                          </Fact>
                        </Facts>
                      </Panel>
                    </FlexBox>
                  </Tab>
                  <Tab text="Attachments (0)">
                    <FlexBox direction="Column" style={{ gap: "0.75rem" }}>
                      <Text>No files are attached to this invoice yet.</Text>
                      <Button icon="attachment" design="Transparent" onClick={() => tell("Attach a file")}>
                        Attach a file
                      </Button>
                    </FlexBox>
                  </Tab>
                </TabContainer>
              </FlexBox>
            ) : null}
          </FlexBox>
        </ObjectPageSection>
      </ObjectPage>
      <Toast open={notice !== null} duration={2500} onClose={() => setNotice(null)}>
        {notice}
      </Toast>
    </>
  );
}
