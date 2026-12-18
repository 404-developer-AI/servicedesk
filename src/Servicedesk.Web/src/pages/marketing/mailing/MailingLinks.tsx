import { useQuery } from "@tanstack/react-query";
import { formatNumber } from "@/lib/format";
import { marketingMailingKeys, marketingMailingsApi, share, type Mailing } from "@/lib/marketing-mailings-api";
import { TD, TH, TableHead } from "../components/shared";

/// Which links were clicked, most clicked first.
export function MailingLinks({ mailing }: { mailing: Mailing }) {
  const links = useQuery({
    queryKey: marketingMailingKeys.links(mailing.id),
    queryFn: () => marketingMailingsApi.links(mailing.id),
    refetchInterval: mailing.state === "Active" ? 15_000 : false,
  }).data ?? [];
  if (links.length === 0) return null;
  const delivered = mailing.sent - mailing.bounced;
  const most = Math.max(1, ...links.map((l) => l.people));
  return (
    <section aria-label="Clicks per link" className="glass-panel max-h-72 shrink-0 overflow-auto">
      <table className="w-full text-sm">
        <TableHead><th className={TH}>Link</th><th className={`${TH} w-2/5`}>People who clicked</th><th className={`${TH} text-right`}>Clicks</th></TableHead>
        <tbody className="divide-y divide-glass">
          {links.map((l, i) => (
            <tr key={l.url ?? `ticket-${i}`} className="hover:bg-glass/60">
              <td className={TD}>
                <div className="text-foreground">{l.label || l.url}</div>
                {(l.label || !l.url) && <div className="max-w-md truncate text-[11px] text-muted-foreground" title={l.url ?? undefined}>{l.url ?? "Ticket button"}</div>}
              </td>
              <td className={TD}>
                <div className="flex items-center gap-3">
                  <div className="h-2 flex-1" aria-hidden="true">
                    <div className="h-full rounded-r bg-primary" style={{ width: `${(l.people / most) * 100}%` }} />
                  </div>
                  <span className="w-24 text-right tabular-nums text-foreground">
                    {formatNumber(l.people)} <span className="text-muted-foreground">({share(l.people, delivered)})</span>
                  </span>
                </div>
              </td>
              <td className={`${TD} text-right tabular-nums text-muted-foreground`}>{formatNumber(l.clicks)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}
