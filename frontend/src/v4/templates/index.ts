export { ListTemplate } from "./ListTemplate";
export type { ListTemplateProps, V4Column, V4FilterTab } from "./ListTemplate";

export { DocumentTemplate } from "./DocumentTemplate";
export type { DocumentAction, DocumentStatusTag, DocumentTemplateProps } from "./DocumentTemplate";

export { InspectionTemplate } from "./InspectionTemplate";
export type {
  DocumentMetaRow,
  InspectionTemplateProps,
} from "./InspectionTemplate";

export { ReportTemplate } from "./ReportTemplate";
export type { ReportSheetColumn, ReportSheetRow, ReportSwitcherItem, ReportTemplateProps } from "./ReportTemplate";

export { PopupTemplate } from "./PopupTemplate";
export type { PopupTabItem, PopupTemplateProps } from "./PopupTemplate";

export type V4TemplateKind = "list" | "card" | "document" | "inspection" | "report" | "popup";
