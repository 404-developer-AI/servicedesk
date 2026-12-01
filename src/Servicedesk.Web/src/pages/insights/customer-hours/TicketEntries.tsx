import { useQuery } from "@tanstack/react-query";
import { customerHoursApi, type CustomerHoursFilter } from "@/lib/customer-hours-api";
import { fmtDate, formatMinutes, nf } from "../insightsFormat";

/// Entries shown per unfolded ticket. More than this points to the CSV.
const ENTRY_LIMIT = 100;

function clock(minutes: number): string {
  return `${String(Math.floor(minutes / 60)).padStart(2, "0")}:${String(minutes % 60).padStart(2, "0")}`;
}

/// The time entries behind one ticket's figures (same period and filters),
/// newest first.
export function TicketEntries({ filter, ticketId }: { filter: CustomerHoursFilter; ticketId: string }) {
  const query = useQuery({
    queryKey: ["insights", "customer-hours", "entries", filter, ticketId],
    queryFn: () => customerHoursApi.entries(filter, ticketId, 0, ENTRY_LIMIT),
    staleTime: 30_000,
    retry: false,
  });

  if (query.isLoading) return <div className="h-16 animate-pulse rounded-md bg-glass" />;
  if (query.isError || !query.data) return <p className="text-xs text-muted-foreground">The time entries could not be loaded.</p>;

  const { items, total } = query.data;
  return (
    <div className="flex flex-col gap-2">
      <table className="w-full border-collapse text-xs">
        <thead>
          <tr className="text-left text-[10px] uppercase tracking-[0.06em] text-muted-foreground">
            <th scope="col" className="py-1 pr-3 font-medium">Date</th>
            <th scope="col" className="py-1 pr-3 font-medium">Time</th>
            <th scope="col" className="py-1 pr-3 text-right font-medium">Hours</th>
            <th scope="col" className="py-1 pr-3 font-medium">Agent</th>
            <th scope="col" className="py-1 pr-3 font-medium">Task type</th>
            <th scope="col" className="py-1 pr-3 font-medium">Description</th>
            <th scope="col" className="py-1 font-medium">Invoiced</th>
          </tr>
        </thead>
        <tbody>
          {items.map((e) => (
            <tr key={e.id} className="border-t border-glass align-top">
              <td className="whitespace-nowrap py-1.5 pr-3 tabular-nums text-foreground">{fmtDate(e.date, true)}</td>
              <td className="whitespace-nowrap py-1.5 pr-3 tabular-nums text-muted-foreground">
                {clock(e.startMinutes)}–{clock(e.endMinutes)}
              </td>
              <td className="whitespace-nowrap py-1.5 pr-3 text-right font-medium tabular-nums text-foreground">
                {formatMinutes(e.minutes)}
              </td>
              <td className="whitespace-nowrap py-1.5 pr-3 text-muted-foreground">{e.agent}</td>
              <td className="whitespace-nowrap py-1.5 pr-3 text-muted-foreground">{e.task}</td>
              <td className="py-1.5 pr-3 whitespace-pre-wrap break-words text-foreground">{e.description}</td>
              <td className="whitespace-nowrap py-1.5 text-muted-foreground">{e.invoiced ? "Yes" : "No"}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {total > items.length && (
        <p className="text-[11px] text-muted-foreground">
          Showing the latest {nf.format(items.length)} of {nf.format(total)} entries — export the entries for the full list.
        </p>
      )}
    </div>
  );
}
