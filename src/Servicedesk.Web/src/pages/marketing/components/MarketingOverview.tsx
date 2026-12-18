import { useQuery } from "@tanstack/react-query";
import { formatNumber } from "@/lib/format";
import { marketingMailingKeys, marketingMailingsApi, share, type Mailing } from "@/lib/marketing-mailings-api";

/// The list and the latest mailings in four numbers.
export function MarketingOverview({ mailings }: { mailings: Mailing[] }) {
  const list = useQuery({ queryKey: marketingMailingKeys.overview(), queryFn: marketingMailingsApi.overview }).data;
  const measured = mailings.filter((m) => m.trackClicks && m.state !== "Draft" && m.sent > 0).slice(0, 10);
  const sum = (key: "sent" | "bounced" | "clicked") => measured.reduce((n, m) => n + m[key], 0);
  const tiles = [
    { label: "Can be mailed", value: list && formatNumber(list.reachable), sub: list && `of ${formatNumber(list.total)} addresses` },
    { label: "New addresses", value: list && formatNumber(list.added), sub: "in the last 30 days" },
    { label: "Unsubscribed", value: list && formatNumber(list.unsubscribed), sub: "in the last 30 days" },
    {
      label: "Clicked",
      value: share(sum("clicked"), sum("sent") - sum("bounced")),
      sub: measured.length === 0 ? "no measured mailings yet" : measured.length === 1 ? "in the last mailing" : `in the last ${measured.length} mailings`,
    },
  ];
  return (
    <dl className="grid grid-cols-2 gap-3 lg:grid-cols-4">
      {tiles.map((t) => (
        <div key={t.label} className="glass-panel px-4 py-3">
          <dt className="text-xs text-muted-foreground">{t.label}</dt>
          <dd className="text-2xl font-semibold text-foreground">{t.value ?? "—"}</dd>
          <dd className="text-xs text-muted-foreground">{t.sub}</dd>
        </div>
      ))}
    </dl>
  );
}
