import * as React from "react";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { testInput, type Mailing, type MailingTestInput } from "@/lib/marketing-mailings-api";
import type { MailTemplateSummary } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";

const PERCENTS = [10, 20, 30, 40, 50, 100];
const HOURS: [number, string][] = [[1, "1 hour"], [2, "2 hours"], [4, "4 hours"], [8, "8 hours"], [24, "1 day"], [48, "2 days"], [72, "3 days"], [168, "1 week"]];

/// The A/B test of a draft: what differs, how many people test it, and what
/// decides the winner. Every choice is saved at once, the subject on leaving it.
export function TestFields({ mailing, templates, disabled, onChange }: {
  mailing: Mailing;
  templates: MailTemplateSummary[];
  disabled: boolean;
  onChange: (test: MailingTestInput | null) => void;
}) {
  const test = testInput(mailing);
  const [subject, setSubject] = React.useState(mailing.testSubject);
  const set = (patch: Partial<MailingTestInput>) => onChange({ ...(test ?? { kind: "Subject", subject, templateId: null, percent: 20, waitHours: 24, winnerBy: "Clicks" }), ...patch });
  const choice = <T extends string | number>(label: string, value: T, options: [T, string][], onPick: (v: T) => void) => (
    <Field label={label}>
      <Select value={String(value)} disabled={disabled} onValueChange={(v) => onPick(options.find(([o]) => String(o) === v)![0])}>
        <SelectTrigger aria-label={label}><SelectValue /></SelectTrigger>
        <SelectContent>{options.map(([o, text]) => <SelectItem key={String(o)} value={String(o)}>{text}</SelectItem>)}</SelectContent>
      </Select>
    </Field>
  );
  return (
    <div className="space-y-3 border-t border-glass pt-4">
      <label className="flex items-center gap-2 text-sm text-foreground">
        <input type="checkbox" checked={!!test} disabled={disabled} onChange={(e) => (e.target.checked ? set({}) : onChange(null))} />
        A/B test: try two versions first
      </label>
      {test && (
        <div className="space-y-4">
          <div className="grid gap-4 sm:grid-cols-2">
            {choice("What differs in version B", test.kind, [["Subject", "Only the subject"], ["Template", "The whole mail"]], (kind) => set({ kind }))}
            {test.kind === "Subject" ? (
              <Field label="Subject of version B" htmlFor="sd-mk-test-subject">
                <Input id="sd-mk-test-subject" value={subject} maxLength={200} onChange={(e) => setSubject(e.target.value)}
                  onBlur={() => { if (subject.trim() !== test.subject) set({ subject: subject.trim() }); }}
                  onKeyDown={(e) => { if (e.key === "Enter") e.currentTarget.blur(); }} />
              </Field>
            ) : (
              <Field label="Template of version B">
                <Select value={test.templateId ?? ""} disabled={disabled} onValueChange={(templateId) => set({ templateId })}>
                  <SelectTrigger aria-label="Template of version B"><SelectValue placeholder="Choose a template" /></SelectTrigger>
                  <SelectContent>
                    {templates.filter((t) => t.id !== mailing.templateId).map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
                  </SelectContent>
                </Select>
              </Field>
            )}
            {choice("Test with", test.percent, PERCENTS.map((p) => [p, p === 100 ? "Everyone, half each" : `${p}% of the recipients`]), (percent) => set({ percent }))}
            {test.percent < 100 && choice("The winner has the most", test.winnerBy, [["Clicks", "Clicks"], ["Opens", "Opens (less reliable)"]], (winnerBy) => set({ winnerBy }))}
            {test.percent < 100 && choice("Decide after", test.waitHours, HOURS.some(([h]) => h === test.waitHours) ? HOURS : [...HOURS, [test.waitHours, `${test.waitHours} hours`]], (waitHours) => set({ waitHours }))}
          </div>
          <p className="text-[11px] text-muted-foreground">
            {test.percent === 100
              ? "Half of the recipients gets version A, the other half version B. You compare the results yourself."
              : "Half of the test group gets version A, the other half version B. The better one then goes to everyone else by itself. With a draw that is version A."}
          </p>
        </div>
      )}
    </div>
  );
}
