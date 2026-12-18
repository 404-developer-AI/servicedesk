import { useQuery } from "@tanstack/react-query";
import { Trophy } from "lucide-react";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { formatNumber } from "@/lib/format";
import { marketingMailingKeys, marketingMailingsApi, share, type Mailing } from "@/lib/marketing-mailings-api";
import { Chip, TD, TH, TableHead } from "../components/shared";
import { useMarketingMutation } from "../components/useMarketingMutation";

/// Below this many people per version the difference is mostly chance.
const FEW = 100;

/// The two versions side by side, and what happens with the rest.
export function TestResults({ mailing }: { mailing: Mailing }) {
  const zone = useServerTimeZone();
  const confirm = useConfirm();
  const { data } = useQuery({
    queryKey: marketingMailingKeys.test(mailing.id),
    queryFn: () => marketingMailingsApi.test(mailing.id),
    refetchInterval: mailing.state === "Active" ? 10_000 : false,
  });
  const choose = useMarketingMutation((version: "A" | "B") => marketingMailingsApi.chooseWinner(mailing.id, version), {
    success: "The rest gets this version.", failure: "Could not choose the winner.",
  });
  if (!data || data.versions.length === 0) return null;

  const running = mailing.state === "Active" || mailing.state === "Paused";
  const by = mailing.testBy === "Clicks" ? "clicks" : "opens";
  const people = `${formatNumber(data.held)} ${data.held === 1 ? "person waits" : "people wait"}`;
  const status = mailing.testWinner
    ? `Version ${mailing.testWinner} went to everyone else from ${formatDateTime(mailing.testDecidedUtc, zone)}.`
    : data.held === 0 || !running ? "Every recipient got one of the two versions, so there is no version for the rest."
      : data.decideUtc ? `${people} for the winner. The version with the most ${by} is chosen on ${formatDateTime(data.decideUtc, zone)}.`
        : `${people} for the winner. First the test mails go out.`;
  const pick = async (version: "A" | "B") => {
    if (await confirm({
      title: `Send version ${version} to the rest`, confirmLabel: `Send version ${version}`,
      description: `${formatNumber(data.held + data.testOpen)} people who are still waiting get version ${version}. You can't change this later.`,
    })) choose.mutate(version);
  };
  const cell = (part: number, whole: number) => <>{formatNumber(part)} <span className="text-muted-foreground">({share(part, whole)})</span></>;
  return (
    <section aria-label="A/B test" className="glass-panel shrink-0 overflow-auto">
      <div className="flex flex-wrap items-center gap-3 px-3 py-2.5">
        <div className="min-w-60 flex-1">
          <h2 className="text-sm font-semibold text-foreground">A/B test</h2>
          <p className="text-xs text-muted-foreground">
            {status}
            {data.versions.some((v) => v.delivered < FEW) && " With so few people per version, the difference can be chance."}
          </p>
        </div>
        {running && !mailing.testWinner && data.held > 0 && (["A", "B"] as const).map((v) => (
          <Button key={v} size="sm" variant="outline" disabled={choose.isPending} onClick={() => void pick(v)}>Choose {v} now</Button>
        ))}
      </div>
      <table className="w-full text-sm">
        <TableHead>
          <th className={TH}>Version</th><th className={`${TH} text-right`}>Delivered</th>
          {mailing.trackClicks && <th className={`${TH} text-right`}>Clicked</th>}
          {mailing.trackOpens && <th className={`${TH} text-right`}>Opened (indication)</th>}
          <th className={`${TH} text-right`}>Answered</th><th className={`${TH} text-right`}>Ticket requested</th>
        </TableHead>
        <tbody className="divide-y divide-glass">
          {data.versions.map((v) => (
            <tr key={v.version}>
              <td className={TD}>
                <div className="flex items-center gap-2 font-medium text-foreground">
                  Version {v.version}
                  {mailing.testWinner === v.version && <Chip tone="primary"><Trophy className="mr-1 h-3 w-3" /> Chosen</Chip>}
                </div>
                <div className="text-[11px] text-muted-foreground">{v.subject}</div>
              </td>
              <td className={`${TD} text-right tabular-nums`}>{formatNumber(v.delivered)}</td>
              {mailing.trackClicks && <td className={`${TD} text-right tabular-nums`}>{cell(v.clicked, v.delivered)}</td>}
              {mailing.trackOpens && <td className={`${TD} text-right tabular-nums`}>{cell(v.opened, v.delivered)}</td>}
              <td className={`${TD} text-right tabular-nums`}>{formatNumber(v.replied)}</td>
              <td className={`${TD} text-right tabular-nums`}>{formatNumber(v.requested)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}
