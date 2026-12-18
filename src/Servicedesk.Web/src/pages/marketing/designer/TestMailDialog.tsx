import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { toast } from "sonner";
import { useAuth } from "@/auth/authStore";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { errorMessage } from "@/lib/http";
import { marketingTemplatesApi, type MailContent } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";

export function TestMailDialog({ content, onClose }: { content: MailContent; onClose: () => void }) {
  const [value, setValue] = React.useState(useAuth().user?.email ?? "");
  const emails = value.split(/[\s,;]+/).filter(Boolean);
  const send = useMutation({
    mutationFn: () => marketingTemplatesApi.sendTest(content, emails),
    onSuccess: () => { toast.success("Test mail sent."); onClose(); },
    onError: (err) => toast.error(errorMessage(err, "Could not send the test mail.")),
  });
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-w-lg">
        <DialogHeader>
          <DialogTitle>Send a test mail</DialogTitle>
          <DialogDescription>
            Sends what is on your screen now, with [Test] before the subject. The unsubscribe link in it really works for that address.
          </DialogDescription>
        </DialogHeader>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (emails.length > 0 && !send.isPending) send.mutate(); }}>
          <Field label="Send to" htmlFor="sd-mk-test" hint="Up to 5 addresses, separated by a comma. Try Outlook, Gmail and a phone: they show mail differently.">
            <Input id="sd-mk-test" autoFocus value={value} maxLength={1000} onChange={(e) => setValue(e.target.value)} />
          </Field>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={emails.length === 0 || emails.length > 5 || send.isPending}>{send.isPending ? "Sending…" : "Send test"}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
