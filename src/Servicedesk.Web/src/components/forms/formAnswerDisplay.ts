import { formatDateTime } from "@/lib/dateFormat";
import type { AppointmentDayAnswer, FormAnswerValue, FormField, ShortTextOrdersAnswer } from "@/lib/forms-api";

/// A stored form answer as one line of text for the read-only form view.

const hmm = (n: number) => `${Math.floor(n / 60)}:${String(n % 60).padStart(2, "0")}`;

export function displayValue(f: FormField, v: FormAnswerValue | undefined, zone: string | null): string {
  if (v === undefined || v === null) return "";
  switch (f.type) {
    case "Checkbox":
      return v === true ? "Yes" : "No";
    case "Dropdown":
      return f.options?.find((o) => o.id === v)?.label ?? String(v);
    case "MultiSelect":
    case "CheckboxGroup":
      return (Array.isArray(v) ? (v as string[]) : []).map((id) => f.options?.find((o) => o.id === id)?.label ?? id).join(", ");
    case "Date": {
      const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(String(v));
      return m ? `${m[3]}/${m[2]}/${m[1]}` : String(v);
    }
    case "DateTime":
      return formatDateTime(String(v), zone);
    case "Duration":
      return hmm(Number(v));
    case "AppointmentDays":
      return (Array.isArray(v) ? (v as AppointmentDayAnswer[]) : [])
        .map((d, i) => `Day ${i + 2}: ${formatDateTime(d.start, zone)} (${hmm(d.minutes)})`).join("; ");
    case "Agent":
    case "Contact":
    case "Queue": {
      if (Array.isArray(v))
        return (v as { name?: string; organizer?: boolean }[])
          .map((a) => `${a.name ?? ""}${a.organizer ? " (organizer)" : ""}`).join(", ");
      const r = v as { name?: string; email?: string };
      return r.name && r.email ? `${r.name} · ${r.email}` : r.name || r.email || "";
    }
    case "ShortText":
      return typeof v === "object" && !Array.isArray(v) && "text" in v ? (v as ShortTextOrdersAnswer).text : String(v);
    case "Invitees":
      return (Array.isArray(v) ? (v as { name?: string; email?: string }[]) : [])
        .map((p) => (p.name && p.email ? `${p.name} · ${p.email}` : p.name || p.email || "")).join(", ");
    case "Attachments":
      return (Array.isArray(v) ? (v as { name?: string }[]) : []).map((a) => a.name ?? "").join(", ");
    default:
      return String(v);
  }
}
