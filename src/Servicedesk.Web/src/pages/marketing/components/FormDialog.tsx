import * as React from "react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import type { MarketingCategory, MarketingTag } from "@/lib/marketing-api";
import { NEW_FORM_TEXTS, marketingFormsApi, type FormTexts, type MarketingForm, type MarketingFormInput } from "@/lib/marketing-forms-api";
import { Field, TagPicker } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

interface TextField { key: keyof FormTexts; label: string; max: number; rows?: number; optional?: boolean; half?: boolean; when?: "askName" | "askCompany" }

const GROUPS: { title: string; hint: string; fields: TextField[] }[] = [
  {
    title: "The page", hint: "Write these texts in the language of your visitors.",
    fields: [
      { key: "title", label: "Title", max: 120 },
      { key: "intro", label: "Introduction (optional)", max: 1000, rows: 3, optional: true },
      { key: "emailLabel", label: "Label of the e-mail field", max: 60, half: true },
      { key: "firstNameLabel", label: "Label of the first name field", max: 60, half: true, when: "askName" },
      { key: "lastNameLabel", label: "Label of the last name field", max: 60, half: true, when: "askName" },
      { key: "companyLabel", label: "Label of the company field", max: 60, half: true, when: "askCompany" },
      { key: "consent", label: "Line above the button (optional)", max: 500, rows: 2, optional: true },
      { key: "button", label: "Button", max: 60, half: true },
      { key: "done", label: "After signing up", max: 500, rows: 2 },
    ],
  },
  {
    title: "The confirmation mail", hint: "Goes out right after someone signs up. Your company details from the settings stand under it.",
    fields: [
      { key: "mailSubject", label: "Subject", max: 150 },
      { key: "mailText", label: "Text", max: 1000, rows: 3 },
      { key: "mailButton", label: "Button in the mail", max: 60, half: true },
      { key: "mailReason", label: "Line under the mail, for who did not sign up", max: 300, rows: 2 },
    ],
  },
  {
    title: "The page behind that mail", hint: "Here the visitor confirms. Only then the address joins the list.",
    fields: [
      { key: "confirmTitle", label: "Title of this page", max: 120 },
      { key: "confirmButton", label: "Button on this page", max: 60, half: true },
      { key: "confirmed", label: "After confirming", max: 500, rows: 2 },
    ],
  },
];

const AREA = "w-full rounded-md border border-glass-strong bg-glass px-3 py-2 text-sm text-foreground outline-none focus-visible:ring-2 focus-visible:ring-ring";

/// Creates or edits a sign-up form.
export function FormDialog({ form, categories, tags, onClose }: {
  form: MarketingForm | null;
  categories: MarketingCategory[];
  tags: MarketingTag[];
  onClose: () => void;
}) {
  const choices = categories.filter((c) => c.kind === "Marketing" && c.isActive);
  const [input, setInput] = React.useState<MarketingFormInput>(() => form
    ? { name: form.name, categoryId: form.categoryId, tagIds: form.tagIds, askName: form.askName, askCompany: form.askCompany, isActive: form.isActive, texts: form.texts }
    : { name: "", categoryId: choices.length === 1 ? choices[0].id : null, tagIds: [], askName: false, askCompany: false, isActive: true, texts: NEW_FORM_TEXTS });
  const set = (patch: Partial<MarketingFormInput>) => setInput((i) => ({ ...i, ...patch }));
  const save = useMarketingMutation(() => marketingFormsApi.save(form?.id ?? null, input), {
    success: "Form saved.", failure: "Could not save the form.", onDone: onClose,
  });
  const complete = !!input.name.trim() && !!input.categoryId
    && GROUPS.every((g) => g.fields.every((f) => f.optional || !!input.texts[f.key].trim()));
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="flex max-h-[90vh] max-w-2xl flex-col">
        <DialogHeader>
          <DialogTitle>{form ? "Sign-up form" : "New sign-up form"}</DialogTitle>
          <DialogDescription>A public page where people put themselves on your list.</DialogDescription>
        </DialogHeader>
        <form className="flex min-h-0 flex-1 flex-col gap-4" onSubmit={(e) => { e.preventDefault(); if (complete) save.mutate(undefined); }}>
          <div className="min-h-0 flex-1 space-y-5 overflow-auto px-1">
            <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Name (only for you)" htmlFor="sd-mk-form-name">
                <Input id="sd-mk-form-name" autoFocus value={input.name} maxLength={60} onChange={(e) => set({ name: e.target.value })} placeholder="e.g. Website footer" />
              </Field>
              <Field label="Subscribes to" hint={choices.length === 0 ? "Add a marketing category on the Mail categories tab first." : undefined}>
                <Select value={input.categoryId ?? ""} onValueChange={(categoryId) => set({ categoryId })}>
                  <SelectTrigger aria-label="Subscribes to"><SelectValue placeholder="Choose a mail category" /></SelectTrigger>
                  <SelectContent>{choices.map((c) => <SelectItem key={c.id} value={c.id}>{c.name}</SelectItem>)}</SelectContent>
                </Select>
              </Field>
            </div>
            <Field label="Tags for who confirms" hint="With a tag you can mail exactly these people.">
              <TagPicker tags={tags} value={input.tagIds} onChange={(tagIds) => set({ tagIds })} allowCreate label="Tags for who confirms" />
            </Field>
            <fieldset className="flex flex-wrap gap-x-5 gap-y-2 text-sm text-foreground">
              <legend className="mb-1.5 text-xs font-medium text-muted-foreground">Also ask (never required)</legend>
              <label className="inline-flex items-center gap-2"><input type="checkbox" checked={input.askName} onChange={(e) => set({ askName: e.target.checked })} /> Name</label>
              <label className="inline-flex items-center gap-2"><input type="checkbox" checked={input.askCompany} onChange={(e) => set({ askCompany: e.target.checked })} /> Company</label>
            </fieldset>
            {GROUPS.map((g) => (
              <section key={g.title} className="space-y-3 border-t border-glass pt-4">
                <div>
                  <h3 className="text-sm font-semibold text-foreground">{g.title}</h3>
                  <p className="text-[11px] text-muted-foreground">{g.hint}</p>
                </div>
                <div className="grid gap-3 sm:grid-cols-2">
                  {g.fields.filter((f) => !f.when || input[f.when]).map((f) => {
                    const props = {
                      id: `sd-mk-form-${f.key}`, value: input.texts[f.key], maxLength: f.max,
                      onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => set({ texts: { ...input.texts, [f.key]: e.target.value } }),
                    };
                    return (
                      <div key={f.key} className={f.half ? undefined : "sm:col-span-2"}>
                        <Field label={f.label} htmlFor={props.id}>
                          {f.rows ? <textarea {...props} rows={f.rows} className={AREA} /> : <Input {...props} />}
                        </Field>
                      </div>
                    );
                  })}
                </div>
              </section>
            ))}
            <label className="flex items-center gap-2 border-t border-glass pt-4 text-sm text-foreground">
              <input type="checkbox" checked={input.isActive} onChange={(e) => set({ isActive: e.target.checked })} /> Open for new sign-ups
            </label>
          </div>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={!complete || save.isPending}>Save</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
