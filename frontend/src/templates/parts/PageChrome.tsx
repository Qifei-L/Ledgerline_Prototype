import { useSyncExternalStore, type ReactElement } from "react";
import {
  Button,
  Menu,
  MenuItem,
  MenuList,
  MenuPopover,
  MenuTrigger,
  Tooltip,
  buttonClassNames,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import { DocumentTableRegular, LinkRegular, ShareRegular } from "@fluentui/react-icons";

export function setting(key: string, initial: boolean) {
  const listeners = new Set<() => void>();
  const read = () => {
    const v = localStorage.getItem(key);
    return v === null ? initial : v === "1";
  };
  return {
    use: () =>
      useSyncExternalStore(
        (on) => {
          listeners.add(on);
          return () => listeners.delete(on);
        },
        read,
        () => initial,
      ),
    set: (value: boolean) => {
      localStorage.setItem(key, value ? "1" : "0");
      listeners.forEach((on) => on());
    },
  };
}

export function useFullScreen(): boolean {
  return useSyncExternalStore(
    (on) => {
      document.addEventListener("fullscreenchange", on);
      return () => document.removeEventListener("fullscreenchange", on);
    },
    () => document.fullscreenElement !== null,
    () => false,
  );
}

export function toggleFullScreen() {
  if (document.fullscreenElement) void document.exitFullscreen();
  else void document.documentElement.requestFullscreen();
}

export const pinned = setting("ll.actionbar.pinned", true);

const useStyles = makeStyles({
  icon: {
    minWidth: "40px",
    [`& .${buttonClassNames.icon}`]: { color: tokens.colorBrandForeground1 },
    "&:disabled": { [`& .${buttonClassNames.icon}`]: { color: tokens.colorNeutralForegroundDisabled } },
  },
  activeIcon: {
    backgroundColor: tokens.colorBrandBackground2,
  },
});

export function IconButton(props: {
  label: string;
  icon: ReactElement;
  disabled?: boolean;
  active?: boolean;
  onClick?: () => void;
}) {
  const s = useStyles();
  return (
    <Tooltip content={props.label} relationship="label">
      <Button
        className={mergeClasses(s.icon, props.active && s.activeIcon)}
        appearance="subtle"
        icon={props.icon}
        disabled={props.disabled}
        aria-pressed={props.active}
        onClick={props.onClick}
      />
    </Tooltip>
  );
}

export function ShareMenu(props: { excel?: boolean; onExcel?: () => void }) {
  const s = useStyles();
  return (
    <Menu>
      <MenuTrigger disableButtonEnhancement>
        <Tooltip content="Share" relationship="label">
          <Button className={s.icon} appearance="subtle" icon={<ShareRegular />} />
        </Tooltip>
      </MenuTrigger>
      <MenuPopover>
        <MenuList>
          <MenuItem icon={<LinkRegular />} onClick={() => void navigator.clipboard.writeText(window.location.href)}>
            Copy link
          </MenuItem>
          {props.excel && (
            <MenuItem
              icon={<DocumentTableRegular />}
              disabled={!props.onExcel}
              onClick={() => props.onExcel?.()}
            >
              Open in Excel
            </MenuItem>
          )}
        </MenuList>
      </MenuPopover>
    </Menu>
  );
}
