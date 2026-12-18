import * as React from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, Loader2, Send } from "lucide-react";
import { PublicShell } from "@/components/PublicShell";
import { Button } from "@/components/ui/button";
import { ApiError, errorMessage } from "@/lib/http";
import { mailTicketApi } from "@/lib/marketing-api";

/// The token in test mails and previews: nothing is asked or stored.
const TEST_TOKEN = "test";
const MAX_MESSAGE = 2000;

/// The page behind a ticket button in a marketing mail. Opening it changes
/// nothing (mail scanners open every link); the button here makes the ticket.
export function PublicMailTicketPage({ token, blockId }: { token: string; blockId: string }) {
  const test = token === TEST_TOKEN;
  const [message, setMessage] = React.useState("");
  const view = useQuery({
    queryKey: ["mail-ticket", token, blockId],
    queryFn: () => mailTicketApi.get(token, blockId),
    enabled: !test,
    retry: false,
    refetchOnWindowFocus: false,
  });
  const send = useMutation({ mutationFn: () => mailTicketApi.request(token, blockId, message.trim()) });

  if (test) {
    return (
      <Message title="This is a test mail">
        In the real mailing the recipient confirms the request here, and can add a message. Only then a ticket is created.
      </Message>
    );
  }
  if (view.isLoading) {
    return (
      <PublicShell>
        <div className="flex items-center gap-3 text-muted-foreground"><Loader2 className="h-5 w-5 animate-spin" /> <span>Loading…</span></div>
      </PublicShell>
    );
  }
  const page = send.data ?? view.data;
  if (!page) {
    return view.error instanceof ApiError && view.error.status === 404
      ? <Message title="This link is not valid">Check that you opened the complete link from the mail, or simply reply to the mail.</Message>
      : <Message title="Something went wrong">This page could not be loaded. Try again in a minute, or simply reply to the mail.</Message>;
  }
  return (
    <PublicShell>
      <div className="sd-mail-ticket space-y-5">
        <header className="space-y-1">
          <h1 className="text-2xl font-semibold text-foreground">{page.title}</h1>
          <p className="text-sm text-muted-foreground">For {page.email}{page.senderName && `, to ${page.senderName}`}</p>
        </header>
        {page.ticketNumber !== null ? (
          <div role="status" className="flex items-start gap-2 text-sm text-foreground">
            <CheckCircle2 className="h-5 w-5 shrink-0 text-primary" />
            <p><span className="font-medium">We have your request.</span> Its number is {page.ticketNumber}. You can close this page.</p>
          </div>
        ) : (
          <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); send.mutate(); }}>
            {page.note && <p className="text-sm text-foreground">{page.note}</p>}
            <div className="space-y-1.5">
              <label htmlFor="sd-mail-ticket-message" className="text-sm font-medium text-foreground">Message (optional)</label>
              <textarea id="sd-mail-ticket-message" rows={4} maxLength={MAX_MESSAGE} value={message} onChange={(e) => setMessage(e.target.value)}
                className="w-full rounded-md border border-glass-strong bg-glass px-3 py-2 text-sm text-foreground outline-none focus-visible:ring-2 focus-visible:ring-ring" />
            </div>
            {send.isError && <p role="alert" className="text-sm text-destructive">{errorMessage(send.error, "Your request could not be sent. Try again in a minute.")}</p>}
            <Button type="submit" disabled={send.isPending}><Send className="mr-1.5 h-4 w-4" /> {send.isPending ? "Sending…" : "Send my request"}</Button>
          </form>
        )}
      </div>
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
