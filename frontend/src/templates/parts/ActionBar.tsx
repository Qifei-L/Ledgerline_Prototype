import { useState, type ReactElement, type ReactNode } from "react";
import { ChevronDownRegular, DeleteRegular, PinOffRegular, PinRegular } from "@fluentui/react-icons";
import {
  Button,
  Divider,
  Menu,
  MenuDivider,
  MenuItem,
  MenuList,
  MenuPopover,
  MenuTrigger,
  Overflow,
  SplitButton,
  type MenuButtonProps,
  OverflowItem,
  Tab,
  TabList,
  Text,
  Toolbar,
  ToolbarButton,
  Tooltip,
  buttonClassNames,
  makeStyles,
  mergeClasses,
  tokens,
  useIsOverflowItemVisible,
  useOverflowMenu,
  useRestoreFocusTarget,
} from "@fluentui/react-components";
import { IconButton, pinned } from "./PageChrome";

export interface Action {
  label: string;
  icon?: ReactElement;
  onClick: () => void;
  disabled?: boolean;
  menu?: Action[];
  split?: boolean;
  hint?: string;
}

function Hint(props: { hint?: string; children: ReactElement }) {
  return props.hint ? (
    <Tooltip content={props.hint} relationship="description" withArrow>
      {props.children}
    </Tooltip>
  ) : (
    props.children
  );
}

export interface ActionGroup {
  label: string;
  actions: Action[];
}

export interface ActionMenu {
  label: string;
  groups: ActionGroup[];
}

export interface ListViewOption {
  id: string;
  label: string;
  custom?: boolean;
}

const useStyles = makeStyles({
  row: {
    display: "flex",
    alignItems: "center",
    flexWrap: "wrap",
    columnGap: tokens.spacingHorizontalXS,
    minHeight: "40px",
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
  },
  toolbar: { paddingLeft: 0, paddingRight: 0, columnGap: tokens.spacingHorizontalXS },
  button: {
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground1,
    paddingLeft: tokens.spacingHorizontalS,
    paddingRight: tokens.spacingHorizontalS,
    [`& .${buttonClassNames.icon}`]: { color: tokens.colorBrandForeground1 },
    "&:disabled, &[aria-disabled=true]": {
      color: tokens.colorNeutralForegroundDisabled,
      [`& .${buttonClassNames.icon}`]: { color: tokens.colorNeutralForegroundDisabled },
    },
  },
  chevron: { marginLeft: tokens.spacingHorizontalXS },
  title: { fontWeight: tokens.fontWeightSemibold, paddingRight: tokens.spacingHorizontalS },
  viewTrigger: {
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    paddingLeft: 0,
    paddingRight: tokens.spacingHorizontalXS,
    minWidth: 0,
  },
  viewItemRow: { display: "flex", alignItems: "center", justifyContent: "space-between", width: "100%", columnGap: tokens.spacingHorizontalM },
  partTitle: { fontSize: tokens.fontSizeBase400, paddingRight: 0 },
  divider: {
    flexGrow: 0,
    height: "24px",
    paddingLeft: tokens.spacingHorizontalS,
    paddingRight: tokens.spacingHorizontalS,
  },
  tab: { fontWeight: tokens.fontWeightRegular },
  part: { borderBottom: "none" },
  spacer: { flexGrow: 1 },
  nowrap: { flexWrap: "nowrap", alignItems: "flex-start" },
  start: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
    minHeight: "40px",
    flexGrow: 1,
    minWidth: 0,
    "& > *": { flexShrink: 0 },
  },
  tabs: { flexGrow: 1, flexShrink: 1, minWidth: 0, flexWrap: "nowrap", overflow: "hidden" },
  more: { fontWeight: tokens.fontWeightRegular, color: tokens.colorNeutralForeground2, flexShrink: 0 },
  greyMenu: { color: tokens.colorNeutralForegroundDisabled },
  tabsTight: { flexGrow: 0 },
  partTab: {
    fontWeight: tokens.fontWeightRegular,
    color: tokens.colorNeutralForeground1,
    minWidth: 0,
    paddingLeft: tokens.spacingHorizontalS,
    paddingRight: tokens.spacingHorizontalS,
    borderRadius: 0,
    borderBottom: `${tokens.strokeWidthThick} solid transparent`,
  },
  partTabOn: { borderBottomColor: tokens.colorBrandStroke1 },
  partRow: { minHeight: "36px", paddingLeft: tokens.spacingHorizontalS },
  end: { display: "flex", alignItems: "center", minHeight: "40px", flexShrink: 0 },
});

export function ActionBar(props: {
  title?: string;
  views?: ListViewOption[];
  activeView?: string;
  onSelectView?: (id: string) => void;
  onDeleteView?: (id: string) => void;
  lead?: ReactNode;
  quick?: Action[];
  groups?: ActionGroup[];
  end?: ReactNode;
  part?: boolean;
  menus?: ActionMenu[];
}) {
  const s = useStyles();
  const restore = useRestoreFocusTarget();
  const groups = (props.groups ?? []).filter((g) => g.actions.length > 0);
  const quick = props.quick ?? [];
  const [current, setCurrent] = useState<string | null>(null);
  const [shown, setShown] = useState(false);
  const [fewer, setFewer] = useState(false);
  const [partTab, setPartTab] = useState<string | null>(null);
  const menus = props.menus ?? [];
  const pin = pinned.use();
  const group = groups.find((g) => g.label === current) ?? groups.find((g) => g.label === "Home") ?? groups[0];
  const rowShown = group && (props.part || pin || shown);
  const open = (label: string) => {
    setCurrent(label);
    setShown(true);
  };
  if (!props.title && !props.lead && quick.length === 0 && !group && !props.end) return null;

  const views = props.views ?? [];
  const currentView = views.find((v) => v.id === props.activeView) ?? views[0];
  const builtInViews = views.filter((v) => !v.custom);
  const customViews = views.filter((v) => v.custom);

  const buttons = (actions: Action[]) =>
    actions.map((a) =>
      a.menu && a.split ? (
        <Menu key={a.label} positioning="below-start">
          <MenuTrigger disableButtonEnhancement>
            {(trigger: MenuButtonProps) => (
              <SplitButton
                className={s.button}
                appearance="subtle"
                icon={a.icon}
                menuButton={{ ...trigger, ...restore, "aria-label": `${a.label} options` }}
                primaryActionButton={{ ...restore, onClick: a.onClick, disabled: a.disabled }}
              >
                {a.label}
              </SplitButton>
            )}
          </MenuTrigger>
          <MenuPopover>
            <MenuList>
              {a.menu.map((m) => (
                <Hint key={m.label} hint={m.hint}>
                  <MenuItem icon={m.icon} disabled={m.disabled} onClick={m.onClick}>
                    {m.label}
                  </MenuItem>
                </Hint>
              ))}
            </MenuList>
          </MenuPopover>
        </Menu>
      ) : a.menu ? (
        <Menu key={a.label}>
          <MenuTrigger disableButtonEnhancement>
            <ToolbarButton {...restore} className={s.button} icon={a.icon} disabled={a.disabled}>
              {a.label}
              <ChevronDownRegular className={s.chevron} />
            </ToolbarButton>
          </MenuTrigger>
          <MenuPopover>
            <MenuList>
              {a.menu.map((m) => (
                <Hint key={m.label} hint={m.hint}>
                  <MenuItem icon={m.icon} disabled={m.disabled} onClick={m.onClick}>
                    {m.label}
                  </MenuItem>
                </Hint>
              ))}
            </MenuList>
          </MenuPopover>
        </Menu>
      ) : (
        <Hint key={a.label} hint={a.hint}>
          <ToolbarButton
            {...restore}
            className={s.button}
            icon={a.icon}
            onClick={a.onClick}
            disabled={a.disabled}
            disabledFocusable={a.disabled && Boolean(a.hint)}
          >
            {a.label}
          </ToolbarButton>
        </Hint>
      ),
    );

  if (props.part) {
    const partGroup = groups.find((g) => g.label === partTab) ?? null;
    return (
      <div>
        <div className={mergeClasses(s.row, s.nowrap, s.part)}>
          <div className={s.start}>
            {props.title && <Text className={mergeClasses(s.title, s.partTitle)}>{props.title}</Text>}
            {props.title && groups.length > 0 && <Divider vertical className={s.divider} />}
            {groups.length > 0 && (
              <Toolbar className={s.toolbar} aria-label={`${props.title ?? ""} actions`}>
                {!fewer &&
                  groups.map((g) => (
                    <ToolbarButton
                      key={g.label}
                      className={mergeClasses(s.partTab, partTab === g.label && s.partTabOn)}
                      appearance="transparent"
                      aria-pressed={partTab === g.label}
                      onClick={() => setPartTab(partTab === g.label ? null : g.label)}
                    >
                      {g.label}
                    </ToolbarButton>
                  ))}
                <ToolbarButton
                  className={s.more}
                  appearance="transparent"
                  onClick={() => {
                    setFewer(!fewer);
                    setPartTab(null);
                  }}
                >
                  {fewer ? "More options" : "Fewer options"}
                </ToolbarButton>
              </Toolbar>
            )}
          </div>
          {props.end && <span className={s.end}>{props.end}</span>}
        </div>
        {partGroup && !fewer && (
          <div className={mergeClasses(s.row, s.part, s.partRow)}>
            <Toolbar className={s.toolbar} aria-label={partGroup.label}>
              {buttons(partGroup.actions)}
            </Toolbar>
          </div>
        )}
      </div>
    );
  }

  const singleInline =
    groups.length === 1 && !props.part && quick.length === 0 && !props.title && !props.lead;
  if (singleInline && group) {
    return (
      <div className={mergeClasses(s.row, s.nowrap)}>
        <div className={s.start}>
          <Toolbar className={s.toolbar} aria-label={group.label}>
            {buttons(group.actions)}
          </Toolbar>
        </div>
        {props.end && <span className={s.end}>{props.end}</span>}
      </div>
    );
  }

  return (
    <div onMouseLeave={() => setShown(false)}>
      <div className={mergeClasses(s.row, s.nowrap, props.part && s.part)}>
        <div className={s.start}>
          {props.title && views.length > 0 && props.onSelectView ? (
            <Menu positioning="below-start">
              <MenuTrigger disableButtonEnhancement>
                <Button
                  className={s.viewTrigger}
                  appearance="transparent"
                  icon={<ChevronDownRegular />}
                  iconPosition="after"
                >
                  {props.title}: {currentView?.label ?? "All"}
                </Button>
              </MenuTrigger>
              <MenuPopover>
                <MenuList>
                  {builtInViews.map((v) => (
                    <MenuItem key={v.id} onClick={() => props.onSelectView?.(v.id)}>
                      {v.label}
                    </MenuItem>
                  ))}
                  {customViews.length > 0 && <MenuDivider />}
                  {customViews.map((v) => (
                    <MenuItem key={v.id} onClick={() => props.onSelectView?.(v.id)}>
                      <span className={s.viewItemRow}>
                        <span>{v.label}</span>
                        {props.onDeleteView && (
                          <Button
                            appearance="transparent"
                            size="small"
                            icon={<DeleteRegular fontSize={14} />}
                            aria-label={`Delete view ${v.label}`}
                            onClick={(e) => {
                              e.stopPropagation();
                              props.onDeleteView?.(v.id);
                            }}
                          />
                        )}
                      </span>
                    </MenuItem>
                  ))}
                </MenuList>
              </MenuPopover>
            </Menu>
          ) : (
            props.title && <Text className={mergeClasses(s.title, props.part && s.partTitle)}>{props.title}</Text>
          )}
          {props.title && (props.lead || quick.length > 0 || group) && <Divider vertical className={s.divider} />}
          {props.lead}
          {quick.length > 0 && (
            <Toolbar className={s.toolbar} aria-label="Actions">
              {buttons(quick)}
            </Toolbar>
          )}
          {group && (
            <Overflow minimumVisible={1}>
              <TabList
                className={mergeClasses(s.tabs, menus.length > 0 && s.tabsTight)}
                size="medium"
                selectedValue={group.label}
                onTabSelect={(_, d) => open(String(d.value))}
              >
                {groups.map((g) => (
                  <OverflowItem key={g.label} id={g.label} priority={g.label === group.label ? 2 : 1}>
                    <Tab value={g.label} className={s.tab}>
                      {g.label}
                    </Tab>
                  </OverflowItem>
                ))}
                <MoreOptions groups={groups} onSelect={open} />
              </TabList>
            </Overflow>
          )}
          {group && menus.length > 0 && (
            <>
              <Divider vertical className={s.divider} />
              <Toolbar className={s.toolbar} aria-label="More actions">
                {!fewer && menus.map((m) => <MenuButton key={m.label} menu={m} />)}
                <ToolbarButton className={s.more} appearance="transparent" onClick={() => setFewer(!fewer)}>
                  {fewer ? "More options" : "Fewer options"}
                </ToolbarButton>
              </Toolbar>
            </>
          )}
        </div>
        {props.end && <span className={s.end}>{props.end}</span>}
      </div>
      {rowShown && (
        <div className={mergeClasses(s.row, props.part && s.part)}>
          <Toolbar className={s.toolbar} aria-label={group.label}>
            {buttons(group.actions)}
          </Toolbar>
          {!props.part && (
            <>
              <span className={s.spacer} />
              <IconButton
                label={pin ? "Unpin the action bar" : "Pin the action bar"}
                icon={pin ? <PinOffRegular /> : <PinRegular />}
                onClick={() => {
                  setShown(false);
                  pinned.set(!pin);
                }}
              />
            </>
          )}
        </div>
      )}
    </div>
  );
}

function MenuItems(props: { actions: Action[] }) {
  return (
    <>
      {props.actions.map((m) =>
        m.menu ? (
          <Menu key={m.label}>
            <MenuTrigger disableButtonEnhancement>
              <MenuItem icon={m.icon} disabled={m.disabled}>
                {m.label}
              </MenuItem>
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                <MenuItems actions={m.menu} />
              </MenuList>
            </MenuPopover>
          </Menu>
        ) : (
          <Hint key={m.label} hint={m.hint}>
            <MenuItem icon={m.icon} disabled={m.disabled} onClick={m.onClick}>
              {m.label}
            </MenuItem>
          </Hint>
        ),
      )}
    </>
  );
}

function MenuButton(props: { menu: ActionMenu }) {
  const s = useStyles();
  const groups = props.menu.groups.filter((g) => g.actions.length > 0);
  const allDisabled = groups.every((g) => g.actions.every((a) => a.disabled));
  const restore = useRestoreFocusTarget();
  return (
    <Menu positioning="below-start">
      <MenuTrigger disableButtonEnhancement>
        <ToolbarButton {...restore} className={mergeClasses(s.button, allDisabled && s.greyMenu)}>
          {props.menu.label}
          <ChevronDownRegular className={s.chevron} />
        </ToolbarButton>
      </MenuTrigger>
      <MenuPopover>
        <MenuList>
          {groups.length === 1 ? (
            <MenuItems actions={groups[0].actions} />
          ) : (
            groups.map((g) => (
              <Menu key={g.label}>
                <MenuTrigger disableButtonEnhancement>
                  <MenuItem>{g.label}</MenuItem>
                </MenuTrigger>
                <MenuPopover>
                  <MenuList>
                    <MenuItems actions={g.actions} />
                  </MenuList>
                </MenuPopover>
              </Menu>
            ))
          )}
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}

function MoreOptions(props: { groups: ActionGroup[]; onSelect: (label: string) => void }) {
  const s = useStyles();
  const { ref, isOverflowing } = useOverflowMenu<HTMLButtonElement>();
  const restore = useRestoreFocusTarget();
  if (!isOverflowing) return null;
  return (
    <Menu>
      <MenuTrigger disableButtonEnhancement>
        <Button {...restore} ref={ref} appearance="transparent" className={s.more}>
          More options
        </Button>
      </MenuTrigger>
      <MenuPopover>
        <MenuList>
          {props.groups.map((g) => (
            <HiddenTab key={g.label} label={g.label} onSelect={props.onSelect} />
          ))}
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}

function HiddenTab(props: { label: string; onSelect: (label: string) => void }) {
  if (useIsOverflowItemVisible(props.label)) return null;
  return <MenuItem onClick={() => props.onSelect(props.label)}>{props.label}</MenuItem>;
}
