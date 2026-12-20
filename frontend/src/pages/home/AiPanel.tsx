import { Fragment, createContext, useContext, useEffect, useMemo, useReducer, useRef, useState, type ClipboardEvent, type DragEvent, type PointerEvent as ReactPointerEvent } from "react";
import { useNavigate } from "react-router-dom";
import { StreamdownTextPrimitive } from "@assistant-ui/react-streamdown";
import { cjk } from "@streamdown/cjk";
import { defaultRemarkPlugins } from "streamdown";
import remarkBreaks from "remark-breaks";
import { LexicalComposerInput } from "@assistant-ui/react-lexical";
import {
  ActionBarPrimitive,
  AssistantModalPrimitive,
  ChainOfThoughtPrimitive,
  QueueItemPrimitive,
  SelectionToolbarPrimitive,
  ThreadListItemPrimitive,
  ThreadListPrimitive,
  createMessageQueue,
  useAui,
  type AppendMessage,
  type MessageQueueController,
  type TriggerAdapter,
  type TriggerItem,
  AssistantRuntimeProvider,
  AttachmentPrimitive,
  ComposerPrimitive,
  ErrorPrimitive,
  MessagePrimitive,
  SuggestionPrimitive,
  ThreadPrimitive,
  useAuiState,
  useExternalStoreRuntime,
  WebSpeechDictationAdapter,
  type DataMessagePartProps,
} from "@assistant-ui/react";
import {
  Avatar,
  Badge,
  Button,
  FluentProvider,
  Input,
  InteractionTag,
  InteractionTagPrimary,
  InteractionTagSecondary,
  Link,
  Menu,
  MenuButton,
  MenuItem,
  MenuItemRadio,
  MenuList,
  MenuPopover,
  MenuTrigger,
  MessageBar,
  MessageBarActions,
  MessageBarBody,
  MessageBarTitle,
  Popover,
  Portal,
  PopoverSurface,
  PopoverTrigger,
  Spinner,
  Tag,
  TagGroup,
  Text,
  Toolbar,
  ToolbarButton,
  ToolbarGroup,
  makeStyles,
  mergeClasses,
  tokens,
} from "@fluentui/react-components";
import {
  AddRegular,
  ArrowClockwiseRegular,
  ArrowUpRegular,
  CheckmarkCircleRegular,
  CheckmarkRegular,
  ChevronDownRegular,
  ChevronRightRegular,
  CopyRegular,
  DeleteRegular,
  DismissCircleRegular,
  DismissRegular,
  DocumentRegular,
  EditRegular,
  EyeRegular,
  FlashRegular,
  MoreHorizontalRegular,
  NavigationRegular,
  OpenRegular,
  PinFilled,
  PinRegular,
  SettingsRegular,
  ShieldCheckmarkRegular,
  StopRegular,
  ThumbDislikeRegular,
  ThumbLikeRegular,
  WarningRegular,
  WindowNewRegular,
  SparkleRegular,
  TextQuoteRegular,
  ClockRegular,
  PinOffRegular,
  ChevronLeftRegular,
  MicRegular,
  MicPulseRegular,
} from "@fluentui/react-icons";
import { ApiError } from "../../api/client";
import { aiApi, type AiAttachment, type AiConversationSummary, type AiStatus } from "../../api/ai";
import { arApApi } from "../../api/arAp";
import { glApi } from "../../api/gl";
import { tradeApi } from "../../api/trade";
import { useSession } from "../../session";
import {
  applyEvent,
  assistantMessage,
  autoTitle,
  failureReason,
  fromDisplay,
  humanTool,
  isApiTool,
  linkify,
  previewView,
  resultDocumentNo,
  stepErrorText,
  stepLabel,
  stepsLine,
  suggestionsFor,
  plainMentions,
  withQuote,
  toAiAttachment,
  toThreadMessage,
  userMessage,
  writePreview,
  type ChatConfirmation,
  type PreviewTable,
  type ChatMessage,
  type ChatStep,
  type PreviewLine,
  type WritePreview,
} from "../../lib/aiChat";
import { theme } from "../../theme";
import { notifyDataChanged, onDataChanged } from "../../lib/dataChanged";
import { amount } from "../../lib/format";
import type { SseEvent } from "../../lib/sse";
import { DOC_TYPES, postedPath } from "../../lib/trade";
import type { AiScreen } from "../../shell/aiContext";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { MAX_ATTACHMENT_BYTES, fileAttachments } from "./attachments";

const useStyles = makeStyles({
  shell: { display: "flex", flexDirection: "column", height: "100%", minHeight: 0, backgroundColor: tokens.colorNeutralBackground1 },
  page: { display: "flex", height: "100vh", backgroundColor: tokens.colorNeutralBackground1 },
  side: {
    display: "flex",
    flexDirection: "column",
    width: "280px",
    flexShrink: 0,
    minHeight: 0,
    padding: tokens.spacingHorizontalS,
    boxSizing: "border-box",
    overflowY: "auto",
    backgroundColor: tokens.colorNeutralBackground2,
    borderRight: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
  },
  sideTitle: {
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalM,
    paddingLeft: tokens.spacingHorizontalS,
    fontWeight: tokens.fontWeightSemibold,
  },
  pageMain: { flexGrow: 1, minWidth: 0 },
  topHead: {
    display: "flex",
    alignItems: "center",
    justifyContent: "space-between",
    columnGap: tokens.spacingHorizontalS,
    height: "44px",
    flexShrink: 0,
    paddingLeft: tokens.spacingHorizontalS,
    paddingRight: tokens.spacingHorizontalS,
  },
  topHeadRight: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalXXS, flexShrink: 0 },
  history: { width: "320px", maxHeight: "420px", overflowY: "auto", padding: tokens.spacingVerticalXS },
  historyRow: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXXS,
    borderRadius: tokens.borderRadiusMedium,
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
  historyActive: { backgroundColor: tokens.colorNeutralBackground1Selected },
  historyTitle: { flexGrow: 1, minWidth: 0, justifyContent: "flex-start", fontWeight: tokens.fontWeightRegular },
  historyText: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  historyEmpty: { padding: tokens.spacingHorizontalM, color: tokens.colorNeutralForeground3 },
  dot: { width: "8px", height: "8px", borderRadius: "50%", flexShrink: 0, backgroundColor: tokens.colorPaletteRedBackground3 },
  thread: { flexGrow: 1, minHeight: 0, display: "flex", flexDirection: "column" },
  viewport: { flexGrow: 1, minHeight: 0, overflowY: "auto", display: "flex", flexDirection: "column", alignItems: "center" },
  column: {
    width: "100%",
    maxWidth: "768px",
    boxSizing: "border-box",
    paddingLeft: tokens.spacingHorizontalL,
    paddingRight: tokens.spacingHorizontalL,
  },
  messages: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalL,
    paddingTop: tokens.spacingVerticalL,
    paddingBottom: tokens.spacingVerticalL,
  },
  hello: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalS, paddingTop: tokens.spacingVerticalXL },
  helloTitle: {
    margin: 0,
    fontSize: tokens.fontSizeHero700,
    lineHeight: tokens.lineHeightHero700,
    fontWeight: tokens.fontWeightRegular,
  },
  helloSub: { color: tokens.colorNeutralForeground2 },
  suggestions: {
    display: "flex",
    flexDirection: "column",
    alignItems: "flex-start",
    rowGap: tokens.spacingVerticalS,
    marginTop: tokens.spacingVerticalXS,
  },
  suggestion: {
    justifyContent: "flex-start",
    textAlign: "start",
    fontWeight: tokens.fontWeightRegular,
    paddingTop: tokens.spacingVerticalS,
    paddingBottom: tokens.spacingVerticalS,
    height: "auto",
    color: tokens.colorNeutralForeground2,
    backgroundColor: tokens.colorNeutralBackground3,
    ":hover": { backgroundColor: tokens.colorNeutralBackground3Hover },
    ":hover:active": { backgroundColor: tokens.colorNeutralBackground3Pressed },
  },
  setup: {
    display: "flex",
    flexDirection: "column",
    alignItems: "flex-start",
    rowGap: tokens.spacingVerticalS,
    marginTop: tokens.spacingVerticalXL,
    padding: tokens.spacingHorizontalL,
    borderRadius: tokens.borderRadiusLarge,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground2,
  },
  setupHead: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalS,
    color: tokens.colorPaletteDarkOrangeForeground1,
  },
  user: {
    alignSelf: "flex-end",
    maxWidth: "85%",
    display: "flex",
    flexDirection: "column",
    alignItems: "flex-end",
    rowGap: tokens.spacingVerticalXXS,
  },
  bubble: {
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalM}`,
    borderRadius: tokens.borderRadiusXLarge,
    backgroundColor: tokens.colorNeutralBackground3,
    wordBreak: "break-word",
  },
  assistant: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalS, minWidth: 0 },
  markdown: {
    lineHeight: tokens.lineHeightBase400,
    wordBreak: "break-word",
    "& p": { marginTop: 0, marginBottom: tokens.spacingVerticalS },
    "& h1, & h2, & h3, & h4": {
      fontSize: tokens.fontSizeBase400,
      lineHeight: tokens.lineHeightBase400,
      fontWeight: tokens.fontWeightSemibold,
      marginTop: tokens.spacingVerticalM,
      marginBottom: tokens.spacingVerticalXS,
    },
    "& ul, & ol": { marginTop: 0, marginBottom: tokens.spacingVerticalS, paddingLeft: tokens.spacingHorizontalXL },
    "& table": {
      borderCollapse: "collapse",
      marginBottom: tokens.spacingVerticalS,
      fontSize: tokens.fontSizeBase200,
      display: "block",
      overflowX: "auto",
    },
    "& th, & td": {
      border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
      padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalS}`,
    },
    "& th": { backgroundColor: tokens.colorNeutralBackground3, fontWeight: tokens.fontWeightSemibold, textAlign: "start" },
    "& code": {
      fontFamily: tokens.fontFamilyMonospace,
      fontSize: tokens.fontSizeBase200,
      backgroundColor: tokens.colorNeutralBackground3,
      borderRadius: tokens.borderRadiusSmall,
      padding: "0 4px",
    },
    "& pre": {
      backgroundColor: tokens.colorNeutralBackground3,
      padding: tokens.spacingHorizontalS,
      borderRadius: tokens.borderRadiusMedium,
      overflowX: "auto",
    },
    "& pre code": { padding: 0, backgroundColor: "transparent" },
    "& blockquote": {
      marginTop: 0,
      marginBottom: tokens.spacingVerticalS,
      marginLeft: 0,
      marginRight: 0,
      paddingLeft: tokens.spacingHorizontalS,
      borderLeft: `${tokens.strokeWidthThick} solid ${tokens.colorNeutralStroke1}`,
      color: tokens.colorNeutralForeground3,
    },
    "& blockquote > *": { marginTop: 0, marginBottom: 0 },
  },
  steps: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalXXS },
  stepsToggle: {
    alignSelf: "flex-start",
    color: tokens.colorNeutralForeground3,
    fontWeight: tokens.fontWeightRegular,
    paddingLeft: 0,
    minWidth: 0,
  },
  step: {
    display: "flex",
    alignItems: "flex-start",
    columnGap: tokens.spacingHorizontalS,
    color: tokens.colorNeutralForeground2,
    paddingLeft: tokens.spacingHorizontalS,
  },
  stepFailed: { color: tokens.colorPaletteRedForeground1 },
  stepIcon: { flexShrink: 0, marginTop: "2px" },
  card: {
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalS,
    padding: tokens.spacingHorizontalM,
    borderRadius: tokens.borderRadiusLarge,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow4,
  },
  cardCancelled: { border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`, boxShadow: "none", color: tokens.colorNeutralForeground2 },
  badge: { flexShrink: 0, whiteSpace: "nowrap" },
  techError: {
    margin: 0,
    paddingLeft: tokens.spacingHorizontalXXL,
    whiteSpace: "pre-wrap",
    wordBreak: "break-word",
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: tokens.fontSizeBase100,
    color: tokens.colorNeutralForeground3,
  },
  cardDone: { border: `${tokens.strokeWidthThin} solid ${tokens.colorPaletteGreenBorder1}`, boxShadow: "none" },
  cardHead: { display: "flex", alignItems: "center", columnGap: tokens.spacingHorizontalS },
  cardTitle: { fontWeight: tokens.fontWeightSemibold, flexGrow: 1 },
  detailsToggle: { alignSelf: "flex-start", paddingLeft: 0, minWidth: 0 },
  previewTable: { borderCollapse: "collapse", width: "100%", fontSize: tokens.fontSizeBase200 },
  previewCell: {
    borderBottom: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalXS}`,
    textAlign: "start",
  },
  num: { textAlign: "end", fontVariantNumeric: "tabular-nums" },
  fields: {
    display: "grid",
    gridTemplateColumns: "auto 1fr",
    columnGap: tokens.spacingHorizontalM,
    rowGap: tokens.spacingVerticalXXS,
    fontSize: tokens.fontSizeBase200,
  },
  fieldLabel: { color: tokens.colorNeutralForeground3 },
  previewText: {
    margin: 0,
    whiteSpace: "pre-wrap",
    fontFamily: tokens.fontFamilyMonospace,
    fontSize: tokens.fontSizeBase200,
    maxHeight: "200px",
    overflowY: "auto",
  },
  buttons: { display: "flex", columnGap: tokens.spacingHorizontalS },
  actions: { display: "flex", columnGap: tokens.spacingHorizontalXXS },
  footer: { alignSelf: "center", paddingTop: tokens.spacingVerticalS, paddingBottom: tokens.spacingVerticalM },
  screenTag: { marginBottom: tokens.spacingVerticalXS, maxWidth: "100%" },
  screenTagItem: { maxWidth: "100%", minWidth: 0 },
  composer: {
    position: "relative",
    display: "flex",
    flexDirection: "column",
    rowGap: tokens.spacingVerticalXS,
    padding: tokens.spacingHorizontalS,
    borderRadius: tokens.borderRadiusXLarge,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke1}`,
    ":focus-within": { border: `${tokens.strokeWidthThin} solid ${tokens.colorBrandStroke1}` },
  },
  composerDrop: { border: `${tokens.strokeWidthThin} dashed ${tokens.colorBrandStroke1}`, backgroundColor: tokens.colorBrandBackground2 },
  composerBar: { justifyContent: "space-between", paddingLeft: 0, paddingRight: 0, paddingTop: 0, paddingBottom: 0 },
  input: {
    position: "relative",
    maxHeight: "160px",
    fontFamily: tokens.fontFamilyBase,
    fontSize: tokens.fontSizeBase300,
    lineHeight: tokens.lineHeightBase300,
    "& .aui-lexical-input": {
      outline: "none",
      whiteSpace: "pre-wrap",
      wordBreak: "break-word",
      paddingTop: tokens.spacingVerticalSNudge,
      paddingBottom: tokens.spacingVerticalSNudge,
    },
    "& .aui-lexical-input p": { margin: 0 },
    "& .aui-directive-chip": {
      paddingLeft: tokens.spacingHorizontalXS,
      paddingRight: tokens.spacingHorizontalXS,
      borderRadius: tokens.borderRadiusMedium,
      backgroundColor: tokens.colorBrandBackground2,
      color: tokens.colorBrandForeground2,
    },
    "& .aui-lexical-placeholder": {
      position: "absolute",
      top: 0,
      left: 0,
      paddingTop: tokens.spacingVerticalSNudge,
      color: tokens.colorNeutralForeground4,
      pointerEvents: "none",
      userSelect: "none",
    },
  },
  attachments: {
    display: "flex",
    flexWrap: "wrap",
    columnGap: tokens.spacingHorizontalS,
    rowGap: tokens.spacingVerticalXS,
    ":empty": { display: "none" },
  },
  attachmentName: { maxWidth: "220px" },
  hint: { color: tokens.colorNeutralForeground3, alignSelf: "center" },
  modeBar: { marginBottom: tokens.spacingVerticalS },
  quote: {
    display: "flex",
    alignItems: "flex-start",
    columnGap: tokens.spacingHorizontalXS,
    padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalS}`,
    borderLeft: `${tokens.strokeWidthThick} solid ${tokens.colorBrandStroke1}`,
    backgroundColor: tokens.colorNeutralBackground2,
    borderRadius: tokens.borderRadiusMedium,
    color: tokens.colorNeutralForeground2,
    fontSize: tokens.fontSizeBase200,
  },
  quoteText: { flexGrow: 1, minWidth: 0, maxHeight: "60px", overflow: "hidden", whiteSpace: "pre-wrap" },
  selectionBar: { borderRadius: tokens.borderRadiusMedium, boxShadow: tokens.shadow16 },
  queued: {
    display: "flex",
    alignItems: "center",
    columnGap: tokens.spacingHorizontalXS,
    padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalS}`,
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground3,
    color: tokens.colorNeutralForeground2,
    fontSize: tokens.fontSizeBase200,
  },
  queuedText: { flexGrow: 1, minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  mentionPopover: {
    position: "absolute",
    zIndex: 1,
    left: 0,
    right: 0,
    bottom: "100%",
    marginBottom: tokens.spacingVerticalXS,
    maxHeight: "280px",
    overflowY: "auto",
    padding: tokens.spacingVerticalXS,
    borderRadius: tokens.borderRadiusMedium,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow16,
  },
  mentionItem: {
    display: "flex",
    alignItems: "baseline",
    columnGap: tokens.spacingHorizontalS,
    width: "100%",
    padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalS}`,
    border: "none",
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: "transparent",
    color: tokens.colorNeutralForeground1,
    fontFamily: tokens.fontFamilyBase,
    fontSize: tokens.fontSizeBase300,
    textAlign: "start",
    cursor: "pointer",
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
    "&[data-highlighted]": { backgroundColor: tokens.colorNeutralBackground1Selected },
  },
  mentionDesc: { color: tokens.colorNeutralForeground3, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  mentionEmpty: { display: "block", padding: tokens.spacingHorizontalS, color: tokens.colorNeutralForeground3 },
  pinMark: { color: tokens.colorNeutralForeground3, flexShrink: 0 },
  listening: { color: tokens.colorPaletteRedForeground1 },
  modeWrite: { color: tokens.colorPaletteDarkOrangeForeground1 },
  fab: { position: "fixed", right: tokens.spacingHorizontalXXL, bottom: tokens.spacingVerticalXXL, zIndex: 1000 },
  fabButton: { boxShadow: tokens.shadow16 },
  resizeLeft: { position: "absolute", zIndex: 1, top: 0, bottom: 0, left: 0, width: "6px", cursor: "ew-resize", touchAction: "none" },
  resizeTop: { position: "absolute", zIndex: 1, top: 0, left: 0, right: 0, height: "6px", cursor: "ns-resize", touchAction: "none" },
  resizeCorner: { position: "absolute", zIndex: 2, top: 0, left: 0, width: "14px", height: "14px", cursor: "nwse-resize", touchAction: "none" },
  floatWindow: {
    position: "relative",
    zIndex: 1000,
    display: "flex",
    flexDirection: "column",
    overflow: "hidden",
    borderRadius: tokens.borderRadiusXLarge,
    border: `${tokens.strokeWidthThin} solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow28,
  },
  disclaimer: { display: "block", textAlign: "center", color: tokens.colorNeutralForeground3, marginTop: tokens.spacingVerticalXS },
});

const PanelContext = createContext<{
  activeId: string | null;
  renaming: { id: string; title: string } | null;
  setRenaming: (v: { id: string; title: string } | null) => void;
  busy: boolean;
  writeMode: boolean;
  messages: ChatMessage[];
  refs: Map<string, string>;
  confirm: (approve: boolean) => void;
  regenerate: () => void;
  edit: (text: string) => void;
  open: (path: string) => void;
}>({
  activeId: null,
  renaming: null,
  setRenaming: () => undefined,
  busy: false,
  writeMode: false,
  messages: [],
  refs: new Map(),
  confirm: () => undefined,
  regenerate: () => undefined,
  edit: () => undefined,
  open: () => undefined,
});

const chatKey = (book: string) => `ledgerline.aiChat.${book}`;

const BUBBLE_SIZE_KEY = "ledgerline.aiBubbleSize";

function storedBubbleSize(): { w: number; h: number } {
  try {
    const v = JSON.parse(localStorage.getItem(BUBBLE_SIZE_KEY) ?? "null") as { w?: unknown; h?: unknown } | null;
    if (v && typeof v.w === "number" && typeof v.h === "number" && v.w >= 360 && v.h >= 420) return { w: v.w, h: v.h };
  } catch {
    localStorage.removeItem(BUBBLE_SIZE_KEY);
  }
  return { w: Math.max(360, Math.round(window.innerWidth / 3)), h: Math.max(420, window.innerHeight - 140) };
}

export function AiPanel(props: {
  book: string;
  screen: AiScreen | null;
  prompt: { text: string } | null;
  onClose?: () => void;
  page?: boolean;
  initialChat?: string | null;
  onChatChange?: (id: string | null) => void;
  floating?: { open: boolean; onOpenChange: (open: boolean) => void };
}) {
  const s = useStyles();
  const book = props.book;
  const navigate = useNavigate();
  const { user, organization, bookPreferences } = useSession();
  const workDate = bookPreferences?.work_date ?? null;
  const [status, setStatus] = useState<AiStatus | null>(null);
  const [chats, setChats] = useState<AiConversationSummary[]>([]);
  const [activeId, setActiveIdState] = useState<string | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [streaming, setStreaming] = useState(false);
  const [serverBusy, setServerBusy] = useState(false);
  const busy = streaming || serverBusy;
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [deleting, setDeleting] = useState<string | null>(null);
  const [historyOpen, setHistoryOpen] = useState(false);
  const [renaming, setRenaming] = useState<{ id: string; title: string } | null>(null);
  const [refs, setRefs] = useState<Map<string, string>>(new Map());
  const [mentions, setMentions] = useState<TriggerItem[]>([]);
  const [useScreen, setUseScreen] = useState(true);
  const [dropping, setDropping] = useState(false);
  const [writeMode, setWriteMode] = useState(false);
  const abort = useRef<AbortController | null>(null);
  const turnInWriteMode = useRef(false);
  const autoConfirmId = useRef<string | null>(null);
  const bubble = useRef<HTMLDivElement>(null);
  const [mount, setMount] = useState<HTMLDivElement | null>(null);
  const [size, setSize] = useState(storedBubbleSize);
  const resize = (dx: boolean, dy: boolean) => (start: ReactPointerEvent<HTMLDivElement>) => {
    start.preventDefault();
    const rect = bubble.current?.getBoundingClientRect();
    if (!rect) return;
    const from = { x: start.clientX, y: start.clientY, w: rect.width, h: rect.height };
    const target = start.currentTarget;
    target.setPointerCapture(start.pointerId);
    let next = { w: from.w, h: from.h };
    const move = (e: PointerEvent) => {
      next = {
        w: dx ? Math.round(Math.min(window.innerWidth - 32, Math.max(360, from.w - (e.clientX - from.x)))) : from.w,
        h: dy ? Math.round(Math.min(window.innerHeight - 140, Math.max(420, from.h - (e.clientY - from.y)))) : from.h,
      };
      setSize(next);
    };
    const up = () => {
      target.removeEventListener("pointermove", move);
      target.removeEventListener("pointerup", up);
      localStorage.setItem(BUBBLE_SIZE_KEY, JSON.stringify(next));
    };
    target.addEventListener("pointermove", move);
    target.addEventListener("pointerup", up);
  };

  const setActiveId = (id: string | null) => {
    setActiveIdState(id);
    if (id) localStorage.setItem(chatKey(book), id);
    else localStorage.removeItem(chatKey(book));
    props.onChatChange?.(id);
  };
  const fail = (e: unknown) => setError(e instanceof Error ? e.message : String(e));
  const loadChats = () =>
    aiApi
      .conversations(book)
      .then((cs) => {
        setChats(cs);
        return cs;
      })
      .catch((e: unknown) => {
        fail(e);
        return [] as AiConversationSummary[];
      });

  const refresh = async (id: string) => {
    const [summary, shown] = await Promise.all([aiApi.conversation(id), aiApi.messages(id)]);
    const restored = fromDisplay(shown, summary.hasPendingConfirmation);
    setMessages(summary.running ? [...restored, assistantMessage()] : restored);
    setServerBusy(summary.running);
  };

  useEffect(() => {
    aiApi.status().then(setStatus).catch(fail);
    setActiveIdState(null);
    setMessages([]);
    setWriteMode(false);
    setServerBusy(false);
    const last = props.initialChat ?? localStorage.getItem(chatKey(book));
    void loadChats().then((cs) => {
      const found = last ? cs.find((c) => c.id === last) : undefined;
      if (found) void openChat(found.id);
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [book]);

  useEffect(() => {
    if (!serverBusy || !activeId || streaming) return;
    const id = activeId;
    const timer = window.setInterval(() => {
      void aiApi
        .conversation(id)
        .then((c) => {
          if (!c.running) {
            void refresh(id).catch(fail);
            void loadChats();
          }
        })
        .catch(() => undefined);
    }, 2000);
    return () => window.clearInterval(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [serverBusy, activeId, streaming]);

  const lookupsVisible = props.floating ? props.floating.open : true;
  const lookupsStale = useRef(true);
  const [lookupsTick, setLookupsTick] = useState(0);
  useEffect(() => {
    lookupsStale.current = true;
    return onDataChanged(() => {
      lookupsStale.current = true;
      setLookupsTick((n) => n + 1);
    });
  }, [book]);
  useEffect(() => {
    if (!lookupsVisible || !lookupsStale.current) return;
    lookupsStale.current = false;
    const bp = `/b/${encodeURIComponent(book)}`;
    const load = () =>
      Promise.all([
        arApApi.allParties(book).catch(() => []),
        glApi.accounts(book).catch(() => []),
        ...DOC_TYPES.map((t) =>
          tradeApi
            .posted(book, t.side, t.kind)
            .then((ds) =>
              ds.map((d) => ({ no: d.document_no, path: `${bp}/${postedPath(t)}/${d.posted_no}`, what: `${t.postedCard} · ${d.posting_date} · ${d.total_gross}` })),
            )
            .catch(() => []),
        ),
      ]).then(([parties, accounts, ...docs]) => {
        const m = new Map<string, string>();
        accounts.forEach((a) => m.set(a.code, `${bp}/gl/accounts/${a.id}`));
        parties.forEach((p) => m.set(p.document_no, `${bp}/${p.kind === "vendor" ? "vendors" : "customers"}/${p.system_id}`));
        docs.flat().forEach((d) => m.set(d.no, d.path));
        setRefs(m);
        setMentions([
          ...parties.map((p): TriggerItem => ({ id: p.document_no, type: p.kind, label: p.document_no, description: p.name })),
          ...accounts.map((a): TriggerItem => ({ id: a.code, type: "account", label: a.code, description: a.name })),
          ...docs.flat().map((d): TriggerItem => ({ id: d.no, type: "document", label: d.no, description: d.what })),
        ]);
      });
    let fired = false;
    const timer = window.setTimeout(() => {
      fired = true;
      void load();
    }, lookupsTick === 0 ? 0 : 1500);
    return () => {
      window.clearTimeout(timer);
      if (!fired) lookupsStale.current = true;
    };
  }, [book, lookupsVisible, lookupsTick]);

  useEffect(() => setUseScreen(true), [props.screen?.path, props.screen?.record]);

  const screenNow = useRef(props.screen);
  useEffect(() => {
    screenNow.current = props.screen;
  }, [props.screen]);
  const leaveDeleted = (e: SseEvent) => {
    if (e.event !== "tool_result" || e.data.status !== "ok" || e.data.name !== "call_api_write") return;
    const deleted = /"request"\s*:\s*"DELETE ([^"?]+)/.exec(String(e.data.summary ?? ""))?.[1];
    const here = screenNow.current;
    if (!deleted || !here?.record) return;
    const page = here.path.split("/").filter(Boolean);
    const last = (p: string[]) => decodeURIComponent(p[p.length - 1] ?? "").toLowerCase();
    if (page.length < 2 || last(page) !== last(deleted.split("/").filter(Boolean))) return;
    setNotice(`${here.record} was deleted, so its page was closed and the list is shown instead.`);
    navigate(`/${page.slice(0, -1).join("/")}`, { replace: true });
  };

  const onEvent = (e: SseEvent) => {
    leaveDeleted(e);
    if (e.event === "confirmation" && turnInWriteMode.current) autoConfirmId.current = String(e.data.id ?? "");
    setMessages((ms) => (ms.length === 0 ? ms : [...ms.slice(0, -1), applyEvent(ms[ms.length - 1], e)]));
  };

  const alreadyHandled = async (id: string, e: ApiError) => {
    setNotice(
      e.code === "Ai.NoPendingConfirmation"
        ? "This change was already confirmed or cancelled, perhaps in another window. The chat now shows what happened."
        : "The assistant is still answering in this chat, perhaps from another window. Wait for it to finish or press Stop.",
    );
    await refresh(id).catch(fail);
  };

  const run = async (go: (id: string, signal: AbortSignal) => Promise<void>, id: string) => {
    const controller = new AbortController();
    abort.current = controller;
    turnInWriteMode.current = writeMode;
    setStreaming(true);
    let failed = false;
    try {
      await go(id, controller.signal);
    } catch (e: unknown) {
      failed = true;
      if (e instanceof ApiError && e.status === 409) {
        await alreadyHandled(id, e);
      } else if (!controller.signal.aborted) {
        onEvent({ event: "error", data: { message: e instanceof Error ? e.message : String(e) } });
      }
    } finally {
      setMessages((ms) => ms.map((m, i) => (i === ms.length - 1 && m.streaming ? { ...m, streaming: false } : m)));
      abort.current = null;
      setStreaming(false);
      void loadChats();
    }
    if (!failed) {
      const [summary, shown] = await Promise.all([aiApi.conversation(id), aiApi.messages(id)]).catch(() => [null, null] as const);
      if (summary?.running) await refresh(id).catch(fail);
      else if (summary && shown) {
        setMessages((ms) => {
          const last = ms[ms.length - 1];
          if (last?.error) return ms;
          const restored = fromDisplay(shown, summary.hasPendingConfirmation);
          return restored.length === ms.length ? restored : ms;
        });
      }
    }
  };

  const screenContext = () =>
    useScreen && props.screen ? { page: props.screen.page, table: null, key: props.screen.record, summary: props.screen.path } : null;

  const send = async (text: string, attachments: AiAttachment[]): Promise<boolean> => {
    setError(null);
    setNotice(null);
    let id = activeId;
    if (!id) {
      try {
        const created = await aiApi.createConversation(book);
        id = created.id;
        setActiveId(id);
        void aiApi.updateConversation(id, { title: autoTitle(text) }).catch(() => undefined);
      } catch (e: unknown) {
        fail(e);
        runtime.thread.composer.setText(text);
        return false;
      }
    }
    setMessages((ms) => [...ms, userMessage(text), assistantMessage()]);
    await run(
      (conv, signal) =>
        aiApi.send(conv, { text, language: "en", workDate, mode: null, context: screenContext(), attachments }, onEvent, signal),
      id,
    );
    return true;
  };

  const confirm = async (approve: boolean, auto = false) => {
    if (!activeId) return;
    setNotice(null);
    autoConfirmId.current = null;
    setMessages((ms) => [
      ...ms.map((m, i) =>
        i === ms.length - 1
          ? {
              ...m,
              confirmation: approve || !m.confirmation ? null : { ...m.confirmation, decision: "cancelled" as const },
              streaming: false,
              steps: m.steps.map((st) =>
                st.status !== "waiting" ? st : approve ? { ...st, status: "confirmed", auto } : { ...st, status: "cancelled" },
              ),
            }
          : m,
      ),
      assistantMessage(),
    ]);
    const chat = activeId;
    await run(async (conv, signal) => {
      if (auto) await aiApi.setWriteMode(chat, true);
      await aiApi.confirm(conv, approve, auto ? "write_mode" : "user", workDate, onEvent, signal);
    }, chat);
    if (approve) notifyDataChanged();
  };

  useEffect(() => {
    if (activeId) void aiApi.setWriteMode(activeId, writeMode).catch(() => undefined);
  }, [activeId, writeMode]);

  const pending = messages[messages.length - 1]?.confirmation ?? null;
  const pendingId = pending && !pending.decision ? pending.id : null;
  useEffect(() => {
    if (writeMode && pendingId && pendingId === autoConfirmId.current && !busy) void confirm(true, true);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [writeMode, pendingId, busy]);

  const regenerate = () => {
    const last = [...messages].reverse().find((m) => m.role === "user");
    if (last && !busy) void send(last.text, []);
  };

  const openChat = async (id: string) => {
    if (streaming) return;
    setError(null);
    setNotice(null);
    setHistoryOpen(false);
    autoConfirmId.current = null;
    try {
      await refresh(id);
      setActiveId(id);
      setWriteMode(false);
    } catch (e: unknown) {
      fail(e);
    }
  };

  const newChat = () => {
    if (busy) return;
    setActiveId(null);
    setMessages([]);
    setError(null);
    setNotice(null);
    setHistoryOpen(false);
    setWriteMode(false);
  };

  const remove = async (id: string) => {
    try {
      await aiApi.deleteConversation(id);
      if (id === activeId) newChat();
      void loadChats();
    } catch (e: unknown) {
      fail(e);
    } finally {
      setDeleting(null);
    }
  };

  const patchChat = async (id: string, body: { title?: string; pinned?: boolean }) => {
    try {
      await aiApi.updateConversation(id, body);
      void loadChats();
    } catch (e: unknown) {
      fail(e);
    }
  };

  const notSetUp = status !== null && !status.configured;
  const canConfigureAi = Boolean(organization?.is_admin || user?.service_admin);
  const openAiSettings = () => {
    props.onClose?.();
    void navigate("/organization");
  };
  const openInNewTab = () => {
    const q = activeId ? `?chat=${encodeURIComponent(activeId)}` : "";
    window.open(`/b/${encodeURIComponent(book)}/assistant${q}`, "_blank");
  };

  const suggestions = suggestionsFor(props.screen?.page ?? null, useScreen ? (props.screen?.record?.split(" · ")[0] ?? null) : null);
  const appendText = (m: AppendMessage) => {
    const text = m.content.flatMap((p) => (p.type === "text" ? [p.text] : [])).join("\n");
    const quote = (m.metadata?.custom as { quote?: { text?: string } } | undefined)?.quote?.text;
    return withQuote(plainMentions(text).trim(), quote);
  };
  const sendRef = useRef<(m: AppendMessage) => Promise<boolean>>(async () => false);
  sendRef.current = (m) => send(appendText(m), (m.attachments ?? []).map(toAiAttachment));
  const queueRef = useRef<MessageQueueController | null>(null);
  const queueBusy = useRef(false);
  const markBusy = () => {
    if (queueBusy.current) return;
    queueBusy.current = true;
    queueRef.current?.notifyBusy();
  };
  const markIdle = () => {
    if (!queueBusy.current) return;
    queueBusy.current = false;
    queueRef.current?.notifyIdle();
  };
  if (!queueRef.current) {
    queueRef.current = createMessageQueue({
      run: (m) => {
        markBusy();
        void sendRef.current(m).then((started) => {
          if (!started) markIdle();
        });
      },
    });
  }
  const queue = queueRef.current;
  const [, bumpQueue] = useReducer((n: number) => n + 1, 0);
  useEffect(() => queue.subscribe(bumpQueue), [queue]);
  useEffect(() => {
    if (busy) markBusy();
    else markIdle();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [busy]);
  const threads = useMemo(
    () =>
      [...chats]
        .sort((a, b) => Number(b.pinned) - Number(a.pinned) || b.updatedAt.localeCompare(a.updatedAt))
        .map((c) => ({
          status: "regular" as const,
          id: c.id,
          title: c.title || undefined,
          custom: { pinned: c.pinned, pending: c.hasPendingConfirmation },
        })),
    [chats],
  );
  const [dictation] = useState(() => (WebSpeechDictationAdapter.isSupported() ? new WebSpeechDictationAdapter() : undefined));
  const runtime = useExternalStoreRuntime({
    messages,
    suggestions: suggestions.map((prompt) => ({ prompt })),
    convertMessage: toThreadMessage,
    isRunning: busy,
    isDisabled: notSetUp,
    onNew: async (m) => {
      await sendRef.current(m);
    },
    queue: queue.adapter,
    onCancel: async () => {
      if (!activeId) {
        abort.current?.abort();
        return;
      }
      const controller = abort.current;
      await aiApi.cancel(activeId).catch(() => controller?.abort());
      if (controller) window.setTimeout(() => controller.abort(), 20000);
    },
    adapters: {
      attachments: fileAttachments,
      dictation,
      threadList: {
        threads,
        onSwitchToThread: (id) => openChat(id),
        onSwitchToNewThread: () => newChat(),
        onRename: (id, title) => patchChat(id, { title }),
        onDelete: (id) => setDeleting(id),
        onUpdateCustom: (id, custom) => patchChat(id, { pinned: custom?.pinned === true }),
      },
    },
  });

  useEffect(() => {
    if (!props.prompt) return;
    runtime.thread.composer.setText(props.prompt.text);
    window.setTimeout(() => document.querySelector<HTMLElement>("[contenteditable][aria-label='Message']")?.focus(), 0);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.prompt]);

  const addFiles = (files: File[]) => {
    const problems: string[] = [];
    const tooBig = files.filter((f) => f.size > MAX_ATTACHMENT_BYTES);
    if (tooBig.length) {
      const mb = (f: File) => `${Math.ceil(f.size / (1024 * 1024))} MB`;
      problems.push(`${tooBig.map((f) => `${f.name} (${mb(f)})`).join(", ")}: not attached. Files can be at most 8 MB.`);
    }
    const noVision = status !== null && !status.supportsVision;
    const images = noVision ? files.filter((f) => f.type.startsWith("image/") && f.size <= MAX_ATTACHMENT_BYTES) : [];
    if (images.length) {
      problems.push(
        `${images.map((f) => f.name).join(", ")}: not attached. The AI model chosen for this organization (${status?.model ?? ""}) cannot read pictures. Send a PDF with text, a spreadsheet or the text itself instead. An organization admin can choose a model that reads pictures in Organization Settings > AI Assistant.`,
      );
    }
    setError(problems.length ? problems.join(" ") : null);
    files
      .filter((f) => f.size <= MAX_ATTACHMENT_BYTES && !images.includes(f))
      .forEach((f) => void runtime.thread.composer.addAttachment(f).catch(fail));
  };
  const onPaste = (e: ClipboardEvent) => {
    const files = Array.from(e.clipboardData.files);
    if (files.length === 0) return;
    e.preventDefault();
    addFiles(files);
  };
  const onDrop = (e: DragEvent) => {
    e.preventDefault();
    setDropping(false);
    addFiles(Array.from(e.dataTransfer.files));
  };


  const historyList = (
    <ThreadListPrimitive.Root>
      <ThreadListPrimitive.New asChild>
        <Button appearance="subtle" icon={<AddRegular />} className={s.historyTitle} disabled={busy}>
          New chat
        </Button>
      </ThreadListPrimitive.New>
      {chats.length === 0 && (
        <Text className={s.historyEmpty} block>
          No chats yet.
        </Text>
      )}
      <ThreadListPrimitive.Items>{() => <ChatItem />}</ThreadListPrimitive.Items>
    </ThreadListPrimitive.Root>
  );

  const body = (
      <PanelContext.Provider
        value={{
          activeId,
          renaming,
          setRenaming,
          busy,
          writeMode,
          messages,
          refs,
          confirm: (approve) => void confirm(approve),
          regenerate,
          edit: (text) => {
            runtime.thread.composer.setText(text);
            document.querySelector<HTMLElement>("[contenteditable][aria-label='Message']")?.focus();
          },
          open: (path) => (props.page ? window.open(path, "_blank") : navigate(path)),
        }}
      >
        <div className={props.page ? s.page : s.shell}>
          {props.page && (
            <nav className={s.side} aria-label="Chats">
              <Text className={s.sideTitle}>Assistant · {book}</Text>
              <div>{historyList}</div>
            </nav>
          )}
          <div className={mergeClasses(s.shell, props.page && s.pageMain)}>
            <div className={s.topHead}>
              {props.page ? (
                <span />
              ) : (
                <Popover open={historyOpen} onOpenChange={(_, d) => setHistoryOpen(d.open)} positioning="below-start">
                  <PopoverTrigger disableButtonEnhancement>
                    <Button appearance="subtle" icon={<NavigationRegular />} aria-label="Chats" title="Chats" />
                  </PopoverTrigger>
                  <PopoverSurface className={s.history} aria-label="Chats">
                    {historyList}
                  </PopoverSurface>
                </Popover>
              )}
              <div className={s.topHeadRight}>
                {messages.length > 0 && (
                  <Button
                    appearance="subtle"
                    icon={<AddRegular />}
                    aria-label="New chat"
                    title="New chat"
                    disabled={busy}
                    onClick={newChat}
                  />
                )}
                {!props.page && (
                  <Button
                    appearance="subtle"
                    icon={<WindowNewRegular />}
                    aria-label="Open in new tab"
                    title="Open in a new browser tab"
                    onClick={openInNewTab}
                  />
                )}
                {canConfigureAi && (
                  <Menu positioning="below-end">
                    <MenuTrigger disableButtonEnhancement>
                      <Button appearance="subtle" icon={<MoreHorizontalRegular />} aria-label="More options" title="More options" />
                    </MenuTrigger>
                    <MenuPopover>
                      <MenuList>
                        <MenuItem icon={<SettingsRegular />} onClick={openAiSettings}>
                          AI Assistant settings
                        </MenuItem>
                      </MenuList>
                    </MenuPopover>
                  </Menu>
                )}
                {props.onClose && (
                  <Button appearance="subtle" icon={<DismissRegular />} aria-label="Close" title="Close" onClick={props.onClose} />
                )}
              </div>
            </div>

            <ThreadPrimitive.Root className={s.thread}>
              <SelectionToolbarPrimitive.Root style={{ zIndex: 1000001 }}>
                <FluentProvider theme={theme} className={s.selectionBar}>
                  <SelectionToolbarPrimitive.Quote asChild>
                    <Button size="small" icon={<TextQuoteRegular />} title="Ask about the selected text">
                      Quote
                    </Button>
                  </SelectionToolbarPrimitive.Quote>
                </FluentProvider>
              </SelectionToolbarPrimitive.Root>
              <ThreadPrimitive.Viewport className={s.viewport}>
                <div className={mergeClasses(s.column, s.messages)}>
                  {notice && (
                    <MessageBar intent="info">
                      <MessageBarBody>{notice}</MessageBarBody>
                      <MessageBarActions
                        containerAction={
                          <Button appearance="transparent" size="small" icon={<DismissRegular />} aria-label="Dismiss" onClick={() => setNotice(null)} />
                        }
                      />
                    </MessageBar>
                  )}
                  {notSetUp ? (
                    <div className={s.setup}>
                      <div className={s.setupHead}>
                        <WarningRegular fontSize={20} />
                        <Text weight="semibold">The AI assistant is not set up yet</Text>
                      </div>
                      <Text>An organization admin chooses the AI provider and enters its API key in AI Assistant settings.</Text>
                      {canConfigureAi ? (
                        <Button appearance="primary" icon={<SettingsRegular />} onClick={openAiSettings}>
                          Configure AI
                        </Button>
                      ) : (
                        <Text className={s.helloSub}>Ask your organization admin to set it up.</Text>
                      )}
                    </div>
                  ) : (
                    <ThreadPrimitive.Empty>
                      <div className={s.hello}>
                        <Text as="h2" className={s.helloTitle}>
                          Hi, how can I help?
                        </Text>
                        <Text className={s.helloSub}>
                          I can look things up in this book, explain entries and draft postings. I ask before every change: nothing changes
                          until you click Confirm.
                        </Text>
                        <div className={s.suggestions}>
                          <ThreadPrimitive.Suggestions>
                            {() => (
                              <SuggestionPrimitive.Trigger send asChild>
                                <Button appearance="subtle" className={s.suggestion}>
                                  <SuggestionPrimitive.Title />
                                </Button>
                              </SuggestionPrimitive.Trigger>
                            )}
                          </ThreadPrimitive.Suggestions>
                        </div>
                      </div>
                    </ThreadPrimitive.Empty>
                  )}
                  <ThreadPrimitive.Messages components={{ UserMessage, AssistantMessage }} />
                </div>
              </ThreadPrimitive.Viewport>
              <div className={mergeClasses(s.column, s.footer)}>
                {error && (
                  <MessageBar intent="error" layout="multiline" className={s.modeBar}>
                    <MessageBarBody>{error}</MessageBarBody>
                    <MessageBarActions
                      containerAction={
                        <Button appearance="transparent" size="small" icon={<DismissRegular />} aria-label="Dismiss" onClick={() => setError(null)} />
                      }
                    />
                  </MessageBar>
                )}
                {props.screen && useScreen && !notSetUp && (
                  <TagGroup size="small" className={s.screenTag} onDismiss={() => setUseScreen(false)} aria-label="Page sent with the question">
                    <Tag
                      value="screen"
                      dismissible
                      appearance="brand"
                      icon={<EyeRegular />}
                      className={s.screenTagItem}
                      title={[props.screen.page, props.screen.record].filter(Boolean).join(" · ")}
                      dismissIcon={{ "aria-label": "Don't send this page", title: "Don't send this page with the question" }}
                    >
                      {`Viewing: ${[props.screen.page, props.screen.record].filter(Boolean).join(" · ")}`}
                    </Tag>
                  </TagGroup>
                )}
                {writeMode && !notSetUp && (
                  <MessageBar intent="warning" layout="multiline" className={s.modeBar}>
                    <MessageBarBody>
                      <MessageBarTitle>Make changes</MessageBarTitle>
                      The assistant changes and posts in this book without asking you for each step. Your own permissions still apply. Only
                      this chat; a new chat asks before changes again.
                    </MessageBarBody>
                    <MessageBarActions>
                      <Button size="small" onClick={() => setWriteMode(false)}>
                        Ask before changes
                      </Button>
                    </MessageBarActions>
                  </MessageBar>
                )}
                <div
                  onPaste={onPaste}
                  onDragOver={(e) => {
                    if (e.dataTransfer.types.includes("Files")) {
                      e.preventDefault();
                      setDropping(true);
                    }
                  }}
                  onDragLeave={() => setDropping(false)}
                  onDrop={onDrop}
                >
                  <Composer
                    busy={busy}
                    dropping={dropping}
                    writeMode={writeMode}
                    setWriteMode={setWriteMode}
                    disabled={notSetUp}
                    onFiles={addFiles}
                    mentions={mentions}
                  />
                </div>
                <Text size={100} className={s.disclaimer}>
                  AI-generated content may be incorrect
                </Text>
              </div>
            </ThreadPrimitive.Root>
          </div>
        </div>
      </PanelContext.Provider>
  );
  const focusInput = () => window.setTimeout(() => document.querySelector<HTMLElement>("[contenteditable][aria-label='Message']")?.focus(), 0);

  return (
    <AssistantRuntimeProvider runtime={runtime}>
      {props.floating ? (
        <AssistantModalPrimitive.Root open={props.floating.open} onOpenChange={props.floating.onOpenChange} unstable_openOnRunStart={false}>
          <Portal>
            <div ref={setMount} />
          </Portal>
          <AssistantModalPrimitive.Anchor className={s.fab}>
            <AssistantModalPrimitive.Trigger asChild>
              <Button
                appearance="primary"
                shape="circular"
                size="large"
                className={s.fabButton}
                icon={props.floating.open ? <ChevronDownRegular /> : <SparkleRegular />}
                aria-label="AI Assistant"
                title={props.floating.open ? "Hide AI Assistant" : "AI Assistant"}
              />
            </AssistantModalPrimitive.Trigger>
          </AssistantModalPrimitive.Anchor>
          {mount && (
            <AssistantModalPrimitive.Content
              ref={bubble}
              side="top"
              align="end"
              sideOffset={12}
              portalProps={{ container: mount }}
              className={s.floatWindow}
              style={{ width: `min(${size.w}px, calc(100vw - 32px))`, height: `min(${size.h}px, calc(100vh - 140px))` }}
              aria-label="AI Assistant"
              onOpenAutoFocus={(e) => {
                e.preventDefault();
                focusInput();
              }}
              onEscapeKeyDown={(e) => {
                if (!(e.target instanceof Node && bubble.current?.contains(e.target))) e.preventDefault();
              }}
            >
              <div className={s.resizeLeft} onPointerDown={resize(true, false)} aria-hidden />
              <div className={s.resizeTop} onPointerDown={resize(false, true)} aria-hidden />
              <div className={s.resizeCorner} onPointerDown={resize(true, true)} aria-hidden title="Drag to resize" />
              {body}
            </AssistantModalPrimitive.Content>
          )}
        </AssistantModalPrimitive.Root>
      ) : (
        body
      )}

      <ConfirmDialog
        open={deleting !== null}
        title="Delete chat"
        onYes={() => deleting && void remove(deleting)}
        onNo={() => setDeleting(null)}
      >
        Do you want to delete this chat?
      </ConfirmDialog>
    </AssistantRuntimeProvider>
  );
}

function useMessageIndex(): number {
  const id = useAuiState((st) => st.message.id);
  return Number(String(id).replace(/^m/, ""));
}

function UserMessage() {
  const s = useStyles();
  const { messages, busy, edit } = useContext(PanelContext);
  const m = messages[useMessageIndex()];
  return (
    <MessagePrimitive.Root className={s.user}>
      <div className={s.bubble}>
        <MessagePrimitive.Parts components={{ Text: MarkdownText }} />
      </div>
      {m && !busy && (
        <Button
          appearance="subtle"
          size="small"
          icon={<EditRegular />}
          aria-label="Edit and ask again"
          title="Edit and ask again"
          onClick={() => edit(m.text)}
        />
      )}
    </MessagePrimitive.Root>
  );
}

function AssistantMessage() {
  const s = useStyles();
  const { messages, busy, regenerate } = useContext(PanelContext);
  const index = useMessageIndex();
  const m = messages[index];
  const isLast = index === messages.length - 1;
  return (
    <MessagePrimitive.Root className={s.assistant}>
      <MessagePrimitive.Parts
        components={{
          Text: MarkdownText,
          ChainOfThought: StepsGroup,
          data: { by_name: { confirmation: Confirmation } },
        }}
      />
      {m?.streaming && m.text === "" && m.steps.length === 0 && <Spinner size="tiny" label="Thinking…" labelPosition="after" />}
      <MessagePrimitive.Error>
        <MessageBar intent="error">
          <MessageBarBody>
            <ErrorPrimitive.Message />
          </MessageBarBody>
        </MessageBar>
      </MessagePrimitive.Error>
      {m && (m.text !== "" || m.error) && (
      <ActionBarPrimitive.Root hideWhenRunning autohide="never" className={s.actions}>
        <ActionBarPrimitive.Copy asChild>
          <Button appearance="subtle" size="small" icon={<CopyRegular />} aria-label="Copy" title="Copy" />
        </ActionBarPrimitive.Copy>
        {/* BACKEND-GAP(missing): no endpoint to record thumbs up / thumbs down feedback on an answer. */}
        <Button appearance="subtle" size="small" icon={<ThumbLikeRegular />} aria-label="Like" title="Like" disabled />
        <Button appearance="subtle" size="small" icon={<ThumbDislikeRegular />} aria-label="Dislike" title="Dislike" disabled />
        {isLast && (
          <Menu positioning="below-start">
            <MenuTrigger disableButtonEnhancement>
              <Button appearance="subtle" size="small" icon={<MoreHorizontalRegular />} aria-label="More actions" title="More actions" />
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                <MenuItem icon={<ArrowClockwiseRegular />} disabled={busy} onClick={regenerate}>
                  Ask again
                </MenuItem>
              </MenuList>
            </MenuPopover>
          </Menu>
        )}
      </ActionBarPrimitive.Root>
      )}
    </MessagePrimitive.Root>
  );
}

const REMARK_PLUGINS = [...Object.values(defaultRemarkPlugins), remarkBreaks];

function MarkdownText() {
  const s = useStyles();
  const { refs, open } = useContext(PanelContext);
  return (
    <StreamdownTextPrimitive
      containerClassName={s.markdown}
      plugins={{ cjk }}
      remarkPlugins={REMARK_PLUGINS}
      controls={false}
      preprocess={(text) => linkify(text, refs)}
      components={{
        a: ({ href, children }) =>
          href?.startsWith("/b/") ? (
            <Link inline onClick={() => open(href)}>
              {children}
            </Link>
          ) : (
            <Link inline href={href} target="_blank" rel="noreferrer">
              {children}
            </Link>
          ),
      }}
    />
  );
}

function StepsGroup() {
  const s = useStyles();
  const { messages } = useContext(PanelContext);
  const m = messages[useMessageIndex()];
  const collapsed = useAuiState((st) => st.chainOfThought.collapsed);
  const steps = m?.steps ?? [];
  const open = !collapsed;
  const running = steps.some((st) => st.status === "running");
  const byId = new Map(steps.map((st) => [st.id, st]));
  return (
    <>
      <ChainOfThoughtPrimitive.Root className={s.steps}>
        <ChainOfThoughtPrimitive.AccordionTrigger asChild>
          <Button
            appearance="transparent"
            size="small"
            className={s.stepsToggle}
            icon={running ? <Spinner size="extra-tiny" /> : open ? <ChevronDownRegular /> : <ChevronRightRegular />}
            iconPosition={running ? "before" : "after"}
          >
            {stepsLine(steps)}
          </Button>
        </ChainOfThoughtPrimitive.AccordionTrigger>
        <ChainOfThoughtPrimitive.Parts>
          {({ part }) => {
            const st = part.type === "tool-call" ? byId.get(part.toolCallId) : undefined;
            return st && (open || st.status === "error") ? <StepRow step={st} open={open} /> : null;
          }}
        </ChainOfThoughtPrimitive.Parts>
      </ChainOfThoughtPrimitive.Root>
      <ResultCards steps={steps} />
    </>
  );
}

function StepRow(props: { step: ChatStep; open: boolean }) {
  const s = useStyles();
  const st = props.step;
  const open = props.open;
  return (
        <Fragment>
        <div className={mergeClasses(s.step, st.status === "error" && s.stepFailed)}>
          <span className={s.stepIcon}>
            {st.status === "running" ? (
              <Spinner size="extra-tiny" />
            ) : st.status === "error" || st.status === "cancelled" ? (
              <DismissCircleRegular />
            ) : st.status === "waiting" ? (
              <WarningRegular />
            ) : (
              <CheckmarkCircleRegular />
            )}
          </span>
          <Text size={200}>
            {stepLabel(st)}
            {st.status === "cancelled" ? " — cancelled" : ""}
            {st.auto ? " — confirmed automatically (Make changes)" : ""}
            {st.status === "error" ? ` — ${failureReason(st.result)}` : ""}
          </Text>
        </div>
        {open && st.status === "error" && (st.result || st.summary) && <pre className={s.techError}>{stepErrorText(st.result ?? st.summary)}</pre>}
        </Fragment>
  );
}

function ResultCards(props: { steps: ChatStep[] }) {
  const s = useStyles();
  const { refs, open } = useContext(PanelContext);
  const done = props.steps.filter(
    (st) =>
      st.status === "ok" && (st.name === "call_api_write" || (!isApiTool(st.name) && /post|create|reverse|apply|void/i.test(st.name))),
  );
  return (
    <>
      {done.map((st) => {
        const no = resultDocumentNo(st.result ?? st.summary);
        if (!no && st.name !== "call_api_write") return null;
        const path = no ? refs.get(no) : undefined;
        return (
          <div key={st.id} className={mergeClasses(s.card, s.cardDone)}>
            <div className={s.cardHead}>
              <CheckmarkCircleRegular color={tokens.colorPaletteGreenForeground1} />
              <Text className={s.cardTitle}>{no && !stepLabel(st).includes(no) ? `${stepLabel(st)} · ${no}` : stepLabel(st)}</Text>
              {path && (
                <Button size="small" icon={<OpenRegular />} onClick={() => open(path)}>
                  Open
                </Button>
              )}
            </div>
          </div>
        );
      })}
    </>
  );
}

function Confirmation(props: DataMessagePartProps<ChatConfirmation>) {
  const s = useStyles();
  const { busy, confirm } = useContext(PanelContext);
  const [details, setDetails] = useState(false);
  const write = writePreview(props.data.preview);
  const cancelled = props.data.decision === "cancelled";
  const restored = props.data.restored === true;
  if (write) return <WriteConfirmation preview={write} restored={restored} cancelled={cancelled} />;
  const view = previewView(props.data.preview);
  const docNo = view.fields.find(([k]) => /document no/i.test(k))?.[1];
  const total = view.fields.find(([k]) => /total gross|amount/i.test(k))?.[1];
  const title = [humanTool(props.data.tool), docNo, total && /^-?\d+(\.\d+)?$/.test(total) ? amount(total) : total]
    .filter(Boolean)
    .join(" · ");
  const hasDetails = view.lines.length > 0 || view.fields.length > 0 || view.text !== "";
  return (
    <div className={mergeClasses(s.card, cancelled && s.cardCancelled)}>
      <div className={s.cardHead}>
        {cancelled ? <DismissCircleRegular /> : <WarningRegular color={tokens.colorPaletteDarkOrangeForeground1} />}
        <Text className={s.cardTitle}>{cancelled ? `Cancelled: ${title || props.data.summary}` : title || props.data.summary}</Text>
      </div>
      {restored && !cancelled && <Text size={200}>{STALE_TEXT}</Text>}
      {hasDetails && (
        <Button
          appearance="transparent"
          size="small"
          className={s.detailsToggle}
          icon={details ? <ChevronDownRegular /> : <ChevronRightRegular />}
          onClick={() => setDetails((v) => !v)}
        >
          Details
        </Button>
      )}
      {details && view.lines.length > 0 && <LinesTable lines={view.lines} />}
      {details && view.fields.length > 0 && (
        <div className={s.fields}>
          {view.fields.map(([k, v]) => (
            <Fragment key={k}>
              <span className={s.fieldLabel}>{k}</span>
              <span>{v}</span>
            </Fragment>
          ))}
        </div>
      )}
      {details && view.text && <pre className={s.previewText}>{view.text}</pre>}
      {!cancelled && (
        <div className={s.buttons}>
          {!restored && (
            <Button appearance="primary" disabled={busy} onClick={() => confirm(true)}>
              Confirm
            </Button>
          )}
          <Button disabled={busy} onClick={() => confirm(false)}>
            Cancel
          </Button>
        </div>
      )}
    </div>
  );
}

function LinesTable(props: { lines: PreviewLine[] }) {
  const s = useStyles();
  return (
    <table className={s.previewTable}>
      <thead>
        <tr>
          <th className={s.previewCell}>Account No.</th>
          <th className={s.previewCell}>Name</th>
          <th className={mergeClasses(s.previewCell, s.num)}>Debit</th>
          <th className={mergeClasses(s.previewCell, s.num)}>Credit</th>
        </tr>
      </thead>
      <tbody>
        {props.lines.map((l, i) => (
          <tr key={i}>
            <td className={s.previewCell}>{l.account}</td>
            <td className={s.previewCell}>{l.name}</td>
            <td className={mergeClasses(s.previewCell, s.num)}>{l.debit && l.debit !== "0" ? amountText(l.debit) : ""}</td>
            <td className={mergeClasses(s.previewCell, s.num)}>{l.credit && l.credit !== "0" ? amountText(l.credit) : ""}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function amountText(v: string): string {
  return /^-?\d+(\.\d+)?$/.test(v) ? amount(v) : v;
}

function DocLinesTable(props: { table: PreviewTable }) {
  const s = useStyles();
  const { columns, rows, more } = props.table;
  return (
    <>
      <table className={s.previewTable}>
        <thead>
          <tr>
            {columns.map((c) => (
              <th key={c.label} className={mergeClasses(s.previewCell, c.numeric && s.num)}>
                {c.label}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={i}>
              {r.map((v, j) => (
                <td key={j} className={mergeClasses(s.previewCell, columns[j]?.numeric && s.num)}>
                  {v}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
      {more ? <Text size={200}>{`${more} more lines`}</Text> : null}
    </>
  );
}

const STALE_TEXT = "This proposal was saved without its details, so it cannot be confirmed here. Cancel it and ask again to get a new proposal.";

function WriteConfirmation(props: { preview: WritePreview; restored: boolean; cancelled: boolean }) {
  const s = useStyles();
  const { busy, writeMode, confirm } = useContext(PanelContext);
  const p = props.preview;
  const stale = props.restored && p.legacy;
  const [tech, setTech] = useState(false);
  const [open, setOpen] = useState(false);
  const showBody = !props.cancelled || open;
  return (
    <div className={mergeClasses(s.card, props.cancelled && s.cardCancelled)}>
      <div className={s.cardHead}>
        {props.cancelled ? <DismissCircleRegular /> : <WarningRegular color={tokens.colorPaletteDarkOrangeForeground1} />}
        <Text className={s.cardTitle}>{props.cancelled ? `Cancelled: ${p.title}` : p.title}</Text>
        {p.posts && !props.cancelled && (
          <Badge appearance="tint" color="warning" shape="rounded" className={s.badge}>
            Posts to the ledger
          </Badge>
        )}
      </div>
      {props.cancelled && (
        <Button
          appearance="transparent"
          size="small"
          className={s.detailsToggle}
          icon={open ? <ChevronDownRegular /> : <ChevronRightRegular />}
          onClick={() => setOpen((v) => !v)}
        >
          {open ? "Hide what was proposed" : "Show what was proposed"}
        </Button>
      )}
      {stale && !props.cancelled && <Text size={200}>{STALE_TEXT}</Text>}
      {writeMode && !props.cancelled && !stale && (
        <Text size={200}>This change was proposed while the chat was asking before changes. Switching to Make changes does not run it; click Confirm to make it.</Text>
      )}
      {showBody && p.fields.length > 0 && (
        <div className={s.fields}>
          {p.fields.map((f, i) => (
            <Fragment key={`${f.label}-${i}`}>
              <span className={s.fieldLabel}>{f.label}</span>
              <span>{f.value ?? `${f.from || "(blank)"} → ${f.to || "(blank)"}`}</span>
            </Fragment>
          ))}
        </div>
      )}
      {showBody && p.table && <DocLinesTable table={p.table} />}
      {showBody && p.entries.length > 0 && (
        <>
          <Text size={200} weight="semibold">
            Ledger entries
          </Text>
          <LinesTable lines={p.entries} />
        </>
      )}
      {!props.cancelled && p.posts && p.entries.length === 0 && !p.legacy && (
        <Text size={200}>{p.note || "There is no preview of the ledger entries for this action. Check the document before you confirm."}</Text>
      )}
      {!props.cancelled && (
        <div className={s.buttons}>
          {!stale && (
            <Button appearance="primary" disabled={busy} onClick={() => confirm(true)}>
              Confirm
            </Button>
          )}
          <Button disabled={busy} onClick={() => confirm(false)}>
            Cancel
          </Button>
        </div>
      )}
      {showBody && p.technical && (
        <Button
          appearance="transparent"
          size="small"
          className={s.detailsToggle}
          icon={tech ? <ChevronDownRegular /> : <ChevronRightRegular />}
          onClick={() => setTech((v) => !v)}
        >
          Technical details
        </Button>
      )}
      {showBody && tech && <pre className={s.previewText}>{p.technical}</pre>}
    </div>
  );
}

function Composer(props: {
  busy: boolean;
  dropping: boolean;
  writeMode: boolean;
  setWriteMode: (v: boolean) => void;
  disabled: boolean;
  onFiles: (files: File[]) => void;
  mentions: TriggerItem[];
}) {
  const s = useStyles();
  const listening = useAuiState((st) => st.composer.dictation != null);
  const mentions = props.mentions;
  const adapter = useMemo<TriggerAdapter>(
    () => ({
      categories: () => MENTION_CATEGORIES,
      categoryItems: (id) => mentions.filter((m) => m.type === id).slice(0, 50),
      search: (query) => {
        const q = query.trim().toLowerCase();
        if (!q) return [];
        return mentions.filter((m) => m.label.toLowerCase().includes(q) || (m.description ?? "").toLowerCase().includes(q)).slice(0, 30);
      },
    }),
    [mentions],
  );
  const picker = useRef<HTMLInputElement>(null);
  return (
    <ComposerPrimitive.TriggerPopoverRoot>
    <ComposerPrimitive.Root className={mergeClasses(s.composer, props.dropping && s.composerDrop)}>
      <ComposerPrimitive.TriggerPopover char="@" adapter={adapter} className={s.mentionPopover} aria-label="Mention a record">
        <ComposerPrimitive.TriggerPopover.Directive />
        <ComposerPrimitive.TriggerPopoverBack className={s.mentionItem}>
          <ChevronLeftRegular /> Back
        </ComposerPrimitive.TriggerPopoverBack>
        <ComposerPrimitive.TriggerPopoverCategories>
          {(cats) =>
            cats.map((c) => (
              <ComposerPrimitive.TriggerPopoverCategoryItem key={c.id} categoryId={c.id} className={s.mentionItem}>
                {c.label}
                <ChevronRightRegular />
              </ComposerPrimitive.TriggerPopoverCategoryItem>
            ))
          }
        </ComposerPrimitive.TriggerPopoverCategories>
        <ComposerPrimitive.TriggerPopoverItems>
          {(items) =>
            items.length === 0 ? (
              <Text size={200} className={s.mentionEmpty}>
                Nothing found
              </Text>
            ) : (
              items.map((it, i) => (
                <ComposerPrimitive.TriggerPopoverItem key={`${it.type}:${it.id}`} item={it} index={i} className={s.mentionItem}>
                  <Text weight="semibold">{it.label}</Text>
                  <Text size={200} className={s.mentionDesc}>
                    {it.description}
                  </Text>
                </ComposerPrimitive.TriggerPopoverItem>
              ))
            )
          }
        </ComposerPrimitive.TriggerPopoverItems>
      </ComposerPrimitive.TriggerPopover>
      <ComposerPrimitive.Queue>
        {() => (
          <div className={s.queued}>
            <ClockRegular />
            <QueueItemPrimitive.Text className={s.queuedText} />
            <QueueItemPrimitive.Remove asChild>
              <Button appearance="subtle" size="small" icon={<DismissRegular />} aria-label="Remove from queue" title="Don't send this" />
            </QueueItemPrimitive.Remove>
          </div>
        )}
      </ComposerPrimitive.Queue>
      <ComposerPrimitive.Quote className={s.quote}>
        <TextQuoteRegular />
        <ComposerPrimitive.QuoteText className={s.quoteText} />
        <ComposerPrimitive.QuoteDismiss asChild>
          <Button appearance="subtle" size="small" icon={<DismissRegular />} aria-label="Remove quote" title="Remove quote" />
        </ComposerPrimitive.QuoteDismiss>
      </ComposerPrimitive.Quote>
      <div className={s.attachments}>
        <ComposerPrimitive.Attachments components={{ Attachment: ComposerAttachment }} />
      </div>
      <LexicalComposerInput className={s.input} placeholder="Ask about this book… (@ to mention a record)" aria-label="Message" />
      <input
        ref={picker}
        type="file"
        multiple
        hidden
        aria-label="Attach files"
        onChange={(e) => {
          props.onFiles(Array.from(e.target.files ?? []));
          e.target.value = "";
        }}
      />
      <Toolbar size="small" aria-label="Message options" className={s.composerBar}>
        <ToolbarGroup>
          <ToolbarButton
            icon={<AddRegular />}
            aria-label="Attach"
            title="Add files up to 8 MB (or paste / drop them)"
            disabled={props.disabled}
            onClick={() => picker.current?.click()}
          />
          <Menu
            checkedValues={{ mode: [props.writeMode ? "write" : "read"] }}
            onCheckedValueChange={(_, d) => props.setWriteMode(d.checkedItems[0] === "write")}
          >
            <MenuTrigger disableButtonEnhancement>
              <MenuButton
                appearance="subtle"
                size="small"
                disabled={props.disabled}
                className={mergeClasses(props.writeMode && s.modeWrite)}
                icon={props.writeMode ? <FlashRegular /> : <ShieldCheckmarkRegular />}
                aria-label={props.writeMode ? "Mode: Make changes" : "Mode: Ask before changes"}
                title="Ask before changes: every change waits for your Confirm. Make changes: the assistant changes and posts without asking."
              >
                {props.writeMode ? "Make changes" : "Ask before changes"}
              </MenuButton>
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                <MenuItemRadio name="mode" value="read" icon={<ShieldCheckmarkRegular />} subText="Every change waits for your Confirm">
                  Ask before changes
                </MenuItemRadio>
                <MenuItemRadio name="mode" value="write" icon={<FlashRegular />} subText="Changes and posts without asking">
                  Make changes
                </MenuItemRadio>
              </MenuList>
            </MenuPopover>
          </Menu>
        </ToolbarGroup>
        <ToolbarGroup>
          {!listening && (
            <ComposerPrimitive.Dictate asChild>
              <ToolbarButton icon={<MicRegular />} aria-label="Dictate" title="Speak instead of typing" />
            </ComposerPrimitive.Dictate>
          )}
          {listening && (
            <ComposerPrimitive.StopDictation asChild>
              <ToolbarButton icon={<MicPulseRegular />} className={s.listening} aria-label="Stop dictation" title="Listening… click to stop" />
            </ComposerPrimitive.StopDictation>
          )}
          {props.busy && (
            <ComposerPrimitive.Cancel asChild>
              <Button appearance="secondary" shape="circular" icon={<StopRegular />} aria-label="Stop" title="Stop" />
            </ComposerPrimitive.Cancel>
          )}
          <ComposerPrimitive.Send asChild>
            <Button
              appearance="primary"
              shape="circular"
              icon={<ArrowUpRegular />}
              aria-label="Send"
              title={props.busy ? "Send after this answer (Enter)" : "Send (Enter)"}
            />
          </ComposerPrimitive.Send>
        </ToolbarGroup>
      </Toolbar>
    </ComposerPrimitive.Root>
    </ComposerPrimitive.TriggerPopoverRoot>
  );
}

const MENTION_CATEGORIES = [
  { id: "customer", label: "Customers" },
  { id: "vendor", label: "Vendors" },
  { id: "account", label: "G/L accounts" },
  { id: "document", label: "Posted documents" },
];

function ChatItem() {
  const s = useStyles();
  const aui = useAui();
  const id = useAuiState((st) => st.threadListItem.id);
  const title = useAuiState((st) => st.threadListItem.title);
  const custom = useAuiState((st) => st.threadListItem.custom);
  const { activeId, busy, renaming, setRenaming } = useContext(PanelContext);
  const pinned = custom?.pinned === true;
  const pending = custom?.pending === true;
  if (renaming?.id === id) {
    const save = () => {
      void aui.threadListItem.rename(renaming.title);
      setRenaming(null);
    };
    return (
      <div className={s.historyRow}>
        <Input
          size="small"
          autoFocus
          value={renaming.title}
          aria-label="Chat name"
          onChange={(_, d) => setRenaming({ id, title: d.value })}
          onKeyDown={(e) => {
            if (e.key === "Enter") save();
            else if (e.key === "Escape") setRenaming(null);
          }}
        />
        <Button appearance="subtle" size="small" icon={<CheckmarkRegular />} aria-label="Save name" onClick={save} />
      </div>
    );
  }
  return (
    <ThreadListItemPrimitive.Root className={mergeClasses(s.historyRow, id === activeId && s.historyActive)}>
      <ThreadListItemPrimitive.Trigger asChild>
        <Button appearance="subtle" className={s.historyTitle} title={pending ? "Waiting for your Confirm" : title || "New chat"}>
          <span className={s.historyText}>
            <ThreadListItemPrimitive.Title fallback="New chat" />
          </span>
        </Button>
      </ThreadListItemPrimitive.Trigger>
      {pending && <span className={s.dot} aria-label="Waiting for your Confirm" />}
      {pinned && <PinFilled className={s.pinMark} aria-label="Pinned" />}
      <Menu positioning="below-end">
        <MenuTrigger disableButtonEnhancement>
          <Button appearance="subtle" size="small" icon={<MoreHorizontalRegular />} aria-label="Chat actions" title="More" />
        </MenuTrigger>
        <MenuPopover>
          <MenuList>
            <MenuItem icon={pinned ? <PinOffRegular /> : <PinRegular />} onClick={() => void aui.threadListItem.updateCustom({ ...custom, pinned: !pinned })}>
              {pinned ? "Unpin" : "Pin"}
            </MenuItem>
            <MenuItem icon={<EditRegular />} onClick={() => setRenaming({ id, title: title ?? "" })}>
              Rename
            </MenuItem>
            <ThreadListItemPrimitive.Delete asChild>
              <MenuItem icon={<DeleteRegular />} disabled={busy}>
                Delete
              </MenuItem>
            </ThreadListItemPrimitive.Delete>
          </MenuList>
        </MenuPopover>
      </Menu>
    </ThreadListItemPrimitive.Root>
  );
}

function ComposerAttachment() {
  const s = useStyles();
  const file = useAuiState((st) => (st.attachment as { file?: File }).file);
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    if (!file || !file.type.startsWith("image/")) return;
    const u = URL.createObjectURL(file);
    setUrl(u);
    return () => URL.revokeObjectURL(u);
  }, [file]);
  return (
    <AttachmentPrimitive.Root>
      <InteractionTag size="small" appearance="outline">
        <InteractionTagPrimary
          hasSecondaryAction
          className={s.attachmentName}
          media={url ? <Avatar shape="square" image={{ src: url }} name={file?.name} /> : undefined}
          icon={url ? undefined : <DocumentRegular />}
        >
          <AttachmentPrimitive.Name />
        </InteractionTagPrimary>
        <AttachmentPrimitive.Remove asChild>
          <InteractionTagSecondary aria-label="Remove" />
        </AttachmentPrimitive.Remove>
      </InteractionTag>
    </AttachmentPrimitive.Root>
  );
}
