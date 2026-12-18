import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Loader2, Upload } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { formatNumber } from "@/lib/format";
import {
  marketingApi, marketingKeys,
  type ConsentBasis, type ImportInspection, type ImportMapping, type ImportOptions, type ImportReport,
} from "@/lib/marketing-api";
import { ConsentFields, Field, TagPicker } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

const NONE = "none";
const COLUMNS: { key: keyof ImportMapping; label: string }[] = [
  { key: "email", label: "E-mail" },
  { key: "firstName", label: "First name" },
  { key: "lastName", label: "Last name" },
  { key: "companyName", label: "Company" },
  { key: "tags", label: "Tags" },
];

/// CSV import: pick a file, say which column is what, check the result (a dry
/// run on the server), then import. Changing an option drops the check, so
/// what is imported is always what was shown.
export function ImportDialog({ onClose }: { onClose: () => void }) {
  const config = useQuery({ queryKey: marketingKeys.config(), queryFn: marketingApi.config }).data;
  const tags = useQuery({ queryKey: marketingKeys.tags(), queryFn: marketingApi.tags }).data ?? [];
  const [file, setFile] = React.useState<File | null>(null);
  const [info, setInfo] = React.useState<ImportInspection | null>(null);
  const [mapping, setMapping] = React.useState<ImportMapping | null>(null);
  const [target, setTarget] = React.useState<ImportOptions["target"]>("Addresses");
  const [basis, setBasis] = React.useState<ConsentBasis | null>(null);
  const [note, setNote] = React.useState("");
  const [tagIds, setTagIds] = React.useState<string[]>([]);
  const [overwrite, setOverwrite] = React.useState(false);
  const [report, setReport] = React.useState<ImportReport | null>(null);
  const [done, setDone] = React.useState(false);

  React.useEffect(() => { setReport(null); }, [mapping, target, basis, note, tagIds, overwrite]);

  const inspect = useMarketingMutation((f: File) => marketingApi.inspectImport(f), {
    failure: "Could not read this file.",
    onDone: (r) => { setInfo(r); setMapping(r.mapping); },
  });
  const run = useMarketingMutation(
    (dryRun: boolean) => marketingApi.runImport(file!, {
      target, mapping: mapping!, consentBasis: basis, consentNote: note, tagIds, overwriteExisting: overwrite, dryRun,
    }).then((r) => ({ r, dryRun })),
    { failure: "The import failed. Nothing was saved.", onDone: ({ r, dryRun }) => { setReport(r); setDone(!dryRun); } },
  );

  const pick = (f: File | undefined) => {
    if (!f) return;
    setFile(f); setInfo(null); setMapping(null); setReport(null);
    inspect.mutate(f);
  };
  const optOuts = target === "OptOuts";
  const ready = !!info && !!mapping && mapping.email >= 0 && (optOuts || !!basis);

  return (
    <Dialog open onOpenChange={(o) => { if (!o && !run.isPending) onClose(); }}>
      <DialogContent className="max-h-[90vh] max-w-2xl overflow-y-auto">
        <DialogHeader>
          <DialogTitle>Import CSV</DialogTitle>
          <DialogDescription>
            The first row must hold the column names.
            {config && ` At most ${formatNumber(config.importMaxRows)} rows and ${config.importMaxFileMb} MB.`} In Excel: Save as → CSV UTF-8.
          </DialogDescription>
        </DialogHeader>

        {done && report ? (
          <ReportView report={report} optOuts={optOuts} done />
        ) : (
          <div className="space-y-4">
            <label className="flex cursor-pointer items-center gap-3 rounded-lg border border-dashed border-glass-strong bg-glass px-4 py-3 text-sm hover:bg-glass-hover">
              {inspect.isPending ? <Loader2 className="h-4 w-4 animate-spin" /> : <Upload className="h-4 w-4 text-primary" />}
              <span className="text-foreground">{file ? file.name : "Choose a CSV file"}</span>
              {info && <span className="text-xs text-muted-foreground">{formatNumber(info.rows)} rows</span>}
              <input type="file" accept=".csv,.txt,text/csv" className="sr-only" aria-label="CSV file"
                onChange={(e) => { pick(e.target.files?.[0]); e.target.value = ""; }} />
            </label>

            {info && mapping && (
              <>
                <fieldset className="space-y-2">
                  <legend className="mb-1 text-xs font-medium text-muted-foreground">What is in this file?</legend>
                  <Choice checked={!optOuts} onSelect={() => setTarget("Addresses")} title="Addresses to add to the list" />
                  <Choice checked={optOuts} onSelect={() => setTarget("OptOuts")} title="People who unsubscribed elsewhere"
                    hint="For example Mailchimp's unsubscribed export. They are not added to the list, only marked as unsubscribed from all marketing mail." />
                </fieldset>

                <div className="grid gap-3 sm:grid-cols-2">
                  {COLUMNS.filter((c) => !optOuts || c.key === "email").map((c) => (
                    <Field key={c.key} label={c.label}
                      hint={sampleOf(info, mapping[c.key]) && `e.g. ${sampleOf(info, mapping[c.key])}`}>
                      <Select
                        value={mapping[c.key] === null || mapping[c.key]! < 0 ? NONE : String(mapping[c.key])}
                        onValueChange={(v) => setMapping({ ...mapping, [c.key]: v === NONE ? (c.key === "email" ? -1 : null) : Number(v) })}
                      >
                        <SelectTrigger aria-label={`Column for ${c.label}`}><SelectValue /></SelectTrigger>
                        <SelectContent>
                          <SelectItem value={NONE}>{c.key === "email" ? "Choose a column" : "Not in this file"}</SelectItem>
                          {info.headers.map((h, i) => <SelectItem key={i} value={String(i)}>{h || `Column ${i + 1}`}</SelectItem>)}
                        </SelectContent>
                      </Select>
                    </Field>
                  ))}
                </div>

                {!optOuts && (
                  <>
                    <ConsentFields basis={basis} note={note} onBasis={setBasis} onNote={setNote} />
                    <Field label="Give all these addresses the tags">
                      <TagPicker label="Tags for this import" tags={tags} value={tagIds} onChange={setTagIds} allowCreate />
                    </Field>
                    <label className="flex items-start gap-2 text-sm">
                      <input type="checkbox" className="mt-1" checked={overwrite} onChange={(e) => setOverwrite(e.target.checked)} />
                      <span>
                        Replace names and companies of addresses already on the list
                        <span className="block text-[11px] text-muted-foreground">Off: only empty fields are filled in.</span>
                      </span>
                    </label>
                  </>
                )}
                {report && <ReportView report={report} optOuts={optOuts} />}
              </>
            )}
          </div>
        )}

        <DialogFooter>
          {done ? <Button onClick={onClose}>Close</Button> : (
            <>
              <Button variant="ghost" onClick={onClose} disabled={run.isPending}>Cancel</Button>
              <Button disabled={!ready || run.isPending || (!!report && report.added + report.existing === 0)}
                onClick={() => run.mutate(!report)}>
                {run.isPending && <Loader2 className="mr-1.5 h-4 w-4 animate-spin" />}
                {report ? "Import" : "Check the file"}
              </Button>
            </>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

function sampleOf(info: ImportInspection, column: number | null): string {
  if (column === null || column < 0) return "";
  const value = info.sample.map((r) => r[column]).find((v) => !!v) ?? "";
  return value.length > 40 ? `${value.slice(0, 40)}…` : value;
}

function Choice({ checked, onSelect, title, hint }: { checked: boolean; onSelect: () => void; title: string; hint?: string }) {
  return (
    <label className="flex cursor-pointer items-start gap-2 text-sm">
      <input type="radio" name="sd-mk-target" className="mt-1" checked={checked} onChange={onSelect} />
      <span>{title}{hint && <span className="block text-[11px] text-muted-foreground">{hint}</span>}</span>
    </label>
  );
}

function ReportView({ report, optOuts, done = false }: { report: ImportReport; optOuts: boolean; done?: boolean }) {
  const lines: [string, number][] = [
    [optOuts ? "New unsubscribes" : "New addresses", report.added],
    [optOuts ? "Already unsubscribed" : "Already on the list", report.existing],
    ["Skipped: not a valid address", report.invalid],
    ["Skipped: twice in the file", report.duplicates],
  ];
  if (!optOuts) {
    lines.push(["New tags", report.newTags]);
    lines.push(["Unsubscribed before (stays so)", report.alreadyOptedOut]);
    lines.push(["Blocked (stays so)", report.alreadyBlocked]);
  }
  const notShown = report.invalid + report.duplicates - report.issues.length;
  return (
    <section className="space-y-3 rounded-lg border border-glass-strong bg-glass p-4">
      <h3 className="text-sm font-semibold text-foreground">{done ? "Import finished" : "What will happen"}</h3>
      <dl className="grid grid-cols-[1fr_auto] gap-x-6 gap-y-1 text-sm">
        {lines.map(([label, n]) => (
          <React.Fragment key={label}>
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="text-right tabular-nums text-foreground">{formatNumber(n)}</dd>
          </React.Fragment>
        ))}
      </dl>
      {report.issues.length > 0 && (
        <div className="max-h-40 overflow-auto border-t border-glass pt-2 text-xs text-muted-foreground">
          {report.issues.map((i) => (
            <div key={i.line}>Line {i.line}: {i.reason}{i.value && <> — <span className="text-foreground">{i.value}</span></>}</div>
          ))}
          {notShown > 0 && <div>…and {formatNumber(notShown)} more.</div>}
        </div>
      )}
    </section>
  );
}
