import * as React from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, Loader2, MailCheck } from "lucide-react";
import { PublicShell } from "@/components/PublicShell";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { ApiError, errorMessage } from "@/lib/http";
import { subscribeApi, type PublicForm } from "@/lib/marketing-forms-api";

/// The public sign-up form. Signing up only sends a confirmation mail.
export function PublicSubscribePage({ formId }: { formId: string }) {
  const form = useQuery({
    queryKey: ["subscribe", formId],
    queryFn: () => subscribeApi.form(formId),
    retry: false,
    refetchOnWindowFocus: false,
  });
  if (form.isLoading) return <Loading />;
  if (!form.data) {
    return form.error instanceof ApiError && (form.error.status === 404 || form.error.status === 400)
      ? <Message title="This form is not available">It may be closed, or the link is not complete.</Message>
      : <Message title="Something went wrong">This page could not be loaded. Try again in a minute.</Message>;
  }
  return <SignupForm formId={formId} form={form.data} />;
}

function SignupForm({ formId, form }: { formId: string; form: PublicForm }) {
  const [input, setInput] = React.useState({ email: "", firstName: "", lastName: "", companyName: "", website: "" });
  const send = useMutation({ mutationFn: () => subscribeApi.signUp(formId, { ...input, email: input.email.trim() }) });
  const field = (key: "email" | "firstName" | "lastName" | "companyName", label: string, autoComplete: string, type = "text") => (
    <div className="space-y-1.5">
      <label htmlFor={`sd-sub-${key}`} className="text-sm font-medium text-foreground">{label}</label>
      <Input id={`sd-sub-${key}`} type={type} required={key === "email"} autoComplete={autoComplete} maxLength={key === "email" ? 254 : 100}
        value={input[key]} onChange={(e) => setInput({ ...input, [key]: e.target.value })} />
    </div>
  );
  return (
    <PublicShell>
      <div className="sd-subscribe space-y-5">
        <header className="space-y-1">
          <h1 className="text-2xl font-semibold text-foreground">{form.title}</h1>
          {form.senderName && <p className="text-sm text-muted-foreground">{form.senderName}</p>}
        </header>
        {send.data ? (
          <div role="status" className="flex items-start gap-2 text-sm text-foreground">
            <MailCheck className="h-5 w-5 shrink-0 text-primary" />
            <p className="whitespace-pre-line">{send.data.done}</p>
          </div>
        ) : (
          <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (!send.isPending) send.mutate(); }}>
            {form.intro && <p className="whitespace-pre-line text-sm text-foreground">{form.intro}</p>}
            {field("email", form.emailLabel, "email", "email")}
            {form.askName && (
              <div className="grid gap-4 sm:grid-cols-2">
                {field("firstName", form.firstNameLabel, "given-name")}
                {field("lastName", form.lastNameLabel, "family-name")}
              </div>
            )}
            {form.askCompany && field("companyName", form.companyLabel, "organization")}
            {/* People never see this field; a robot that fills in everything gives itself away. */}
            <div aria-hidden="true" className="absolute -left-[9999px] h-px w-px overflow-hidden">
              <label htmlFor="sd-sub-website">Website</label>
              <input id="sd-sub-website" name="website" tabIndex={-1} autoComplete="off" value={input.website}
                onChange={(e) => setInput({ ...input, website: e.target.value })} />
            </div>
            {form.consent && <p className="whitespace-pre-line text-xs text-muted-foreground">{form.consent}</p>}
            {send.isError && <p role="alert" className="text-sm text-destructive">{errorMessage(send.error, "Signing up did not work. Try again in a minute.")}</p>}
            <Button type="submit" disabled={send.isPending || !input.email.trim()}>{form.button}</Button>
          </form>
        )}
      </div>
    </PublicShell>
  );
}

/// Behind the link in the confirmation mail. Opening it changes nothing (mail
/// scanners open every link); the button here puts the address on the list.
export function PublicSubscribeConfirmPage({ token }: { token: string }) {
  const view = useQuery({
    queryKey: ["subscribe-confirm", token],
    queryFn: () => subscribeApi.get(token),
    retry: false,
    refetchOnWindowFocus: false,
  });
  const confirm = useMutation({ mutationFn: () => subscribeApi.confirm(token) });
  if (view.isLoading) return <Loading />;
  const page = confirm.data ?? view.data;
  if (!page) {
    return view.error instanceof ApiError && view.error.status === 404
      ? <Message title="This link does not work any more">It expired, or it is not complete. Sign up again to get a new mail.</Message>
      : <Message title="Something went wrong">This page could not be loaded. Try again in a minute.</Message>;
  }
  return (
    <PublicShell>
      <div className="sd-subscribe space-y-5">
        <header className="space-y-1">
          <h1 className="text-2xl font-semibold text-foreground">{page.title}</h1>
          <p className="text-sm text-muted-foreground">{page.email}{page.senderName && ` · ${page.senderName}`}</p>
        </header>
        {page.confirmed ? (
          <div role="status" className="flex items-start gap-2 text-sm text-foreground">
            <CheckCircle2 className="h-5 w-5 shrink-0 text-primary" />
            <p className="whitespace-pre-line">{page.done}</p>
          </div>
        ) : (
          <div className="space-y-4">
            {confirm.isError && <p role="alert" className="text-sm text-destructive">{errorMessage(confirm.error, "Confirming did not work. Try again in a minute.")}</p>}
            <Button disabled={confirm.isPending} onClick={() => confirm.mutate()}>{page.button}</Button>
          </div>
        )}
      </div>
    </PublicShell>
  );
}

function Loading() {
  return (
    <PublicShell>
      <div className="flex items-center gap-3 text-muted-foreground"><Loader2 className="h-5 w-5 animate-spin" /> <span>Loading…</span></div>
    </PublicShell>
  );
}

function Message({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <PublicShell>
      <div className="flex flex-col items-start gap-3">
        <AlertCircle className="h-6 w-6 text-muted-foreground" />
        <h1 className="text-xl font-semibold text-foreground">{title}</h1>
        <p className="text-sm text-muted-foreground">{children}</p>
      </div>
    </PublicShell>
  );
}
