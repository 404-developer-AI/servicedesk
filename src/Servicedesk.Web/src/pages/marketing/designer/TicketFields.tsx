import { useQuery } from "@tanstack/react-query";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { agentQueueApi } from "@/lib/queue-access-api";
import type { MailBlock } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";
import { TokenField } from "./fields";

/// What a ticket button makes: the queue, the subject and the confirmation.
export function TicketFields({ block: b, id, onChange }: {
  block: MailBlock;
  id: (name: string) => string;
  onChange: (patch: Partial<MailBlock>) => void;
}) {
  const queues = useQuery({ queryKey: ["accessible-queues"], queryFn: agentQueueApi.list, staleTime: 60_000 });
  const list = (queues.data ?? []).filter((q) => q.isActive);
  const hidden = !!b.queueId && queues.isSuccess && !list.some((q) => q.id === b.queueId);
  return (<>
    <Field label="Queue" hint={hidden
      ? "This queue is closed or you have no access to it. Choose another one before you send."
      : "The ticket is created here, with the recipient as the contact."}>
      <Select value={hidden ? "" : b.queueId ?? ""} onValueChange={(queueId) => onChange({ queueId })}>
        <SelectTrigger aria-label="Queue"><SelectValue placeholder="Choose a queue" /></SelectTrigger>
        <SelectContent>{list.map((q) => <SelectItem key={q.id} value={q.id}>{q.name}</SelectItem>)}</SelectContent>
      </Select>
    </Field>
    <TokenField id={id("title")} label="Ticket subject (empty = text on the button)" value={b.title ?? ""} maxLength={300} onChange={(title) => onChange({ title })} />
    <TokenField id={id("note")} label="Text on the confirmation page (optional)" value={b.note ?? ""} maxLength={300} onChange={(note) => onChange({ note })} />
    <p className="text-[11px] text-muted-foreground">
      The button opens a page where the recipient confirms and can add a message. Only then a ticket is made, once per person.
    </p>
  </>);
}
