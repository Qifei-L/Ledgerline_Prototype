import { useState, type ReactNode } from "react";
import {
  Button,
  FlexBox,
  Form,
  FormItem,
  Label,
  Menu,
  MenuItem,
  Tab,
  TabContainer,
  Text,
  Title,
  ToggleButton,
  Toolbar,
  ToolbarButton,
} from "@ui5/webcomponents-react";
import "@ui5/webcomponents-icons/dist/hint.js";
import "@ui5/webcomponents-icons/dist/slim-arrow-down.js";

export type Act = { text: string; icon?: string; disabled?: boolean };
export type ActGroup = { label: string; actions: Act[] };
export type ActMenu = { label: string; disabled?: boolean; groups: ActGroup[] };

export function ActionTabs(p: {
  id: string;
  groups: ActGroup[];
  menus?: ActMenu[];
  factbox: boolean;
  onFactbox: (open: boolean) => void;
  onAction: (text: string) => void;
}) {
  const [group, setGroup] = useState(p.groups[0].label);
  const [menu, setMenu] = useState<string | null>(null);
  const menus = p.menus ?? [];
  return (
    <FlexBox alignItems="Start" style={{ gap: "0.5rem" }}>
      <TabContainer
        style={{ flex: "1 1 auto", minWidth: 0 }}
        headerBackgroundDesign="Transparent"
        contentBackgroundDesign="Transparent"
        onTabSelect={(e) => setGroup(e.detail.tab.text ?? p.groups[0].label)}
      >
        {p.groups.map((g) => (
          <Tab key={g.label} text={g.label} selected={g.label === group}>
            <Toolbar design="Transparent" alignContent="Start" style={{ borderBottom: "none" }}>
              {g.actions.map((a) => (
                <ToolbarButton
                  key={a.text}
                  design="Transparent"
                  icon={a.icon}
                  text={a.text}
                  disabled={a.disabled}
                  onClick={() => p.onAction(a.text)}
                />
              ))}
            </Toolbar>
          </Tab>
        ))}
      </TabContainer>
      <FlexBox alignItems="Center" style={{ gap: "0.25rem", height: "2.75rem" }}>
        {menus.map((m) => (
          <Button
            key={m.label}
            id={`${p.id}-menu-${m.label}`}
            design="Transparent"
            endIcon="slim-arrow-down"
            disabled={m.disabled}
            onClick={() => setMenu(m.label)}
          >
            {m.label}
          </Button>
        ))}
        <ToggleButton
          icon="hint"
          design="Transparent"
          pressed={p.factbox}
          tooltip={p.factbox ? "Hide FactBox pane" : "Show FactBox pane"}
          accessibleName="FactBox pane"
          onClick={() => p.onFactbox(!p.factbox)}
        />
      </FlexBox>
      {menus
        .filter((m) => m.groups.length)
        .map((m) => (
          <Menu
            key={m.label}
            opener={`${p.id}-menu-${m.label}`}
            open={menu === m.label}
            onClose={() => setMenu(null)}
            onItemClick={(e) => p.onAction(e.detail.text)}
          >
            {m.groups.map((g) => (
              <MenuItem key={g.label} text={g.label}>
                {g.actions.map((a) => (
                  <MenuItem key={a.text} text={a.text} icon={a.icon} disabled={a.disabled} />
                ))}
              </MenuItem>
            ))}
          </Menu>
        ))}
    </FlexBox>
  );
}

export function Facts(p: { children: ReactNode }) {
  return (
    <Form layout="S1 M1 L1 XL1" labelSpan="S12 M12 L12 XL12">
      {p.children}
    </Form>
  );
}

export function Fact(p: { label: string; children: ReactNode }) {
  return (
    <FormItem labelContent={<Label>{p.label}</Label>}>{typeof p.children === "string" ? <Text>{p.children}</Text> : p.children}</FormItem>
  );
}

export function Amount(p: { strong?: boolean; children: string }) {
  const style = { display: "block", textAlign: "end", paddingInlineEnd: "0.5rem" } as const;
  return p.strong ? (
    <Title level="H5" style={style}>
      {p.children}
    </Title>
  ) : (
    <Text style={style}>{p.children}</Text>
  );
}
