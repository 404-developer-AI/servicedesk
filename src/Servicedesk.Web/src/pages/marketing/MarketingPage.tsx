import * as React from "react";
import { useRouterState } from "@tanstack/react-router";
import { Ban, ClipboardPen, Filter, Inbox, LayoutTemplate, Mailbox, Send, Tag, Tags, Upload, UserPlus } from "lucide-react";
import { Button } from "@/components/ui/button";
import { ViewTabs } from "@/components/ViewTabs";
import { AddressDialog } from "./components/AddressDialog";
import { AddressesTab } from "./components/AddressesTab";
import { CategoriesTab } from "./components/CategoriesTab";
import { ExclusionsTab } from "./components/ExclusionsTab";
import { FormsTab } from "./components/FormsTab";
import { ImportDialog } from "./components/ImportDialog";
import { MailingsTab } from "./components/MailingsTab";
import { useMarketingStatus } from "./components/useMarketingStatus";
import { ReviewTab } from "./components/ReviewTab";
import { SegmentsTab } from "./components/SegmentsTab";
import { TagsTab } from "./components/TagsTab";
import { TemplatesTab } from "./components/TemplatesTab";

type Tab = "addresses" | "mailings" | "templates" | "forms" | "review" | "segments" | "tags" | "categories" | "exclusions";

/// Marketing — the mailing list, kept apart from contacts and companies.
/// `?address=<id>` and `?form=<id>` open one of them (global search), `?tab=mailings` and
/// `?tab=templates` those tabs (back from a mailing or the designer). Per-user flag, server-enforced.
export function MarketingPage() {
  const status = useMarketingStatus();
  const [tab, setTab] = React.useState<Tab>("addresses");
  const [importing, setImporting] = React.useState(false);
  /// undefined = closed, null = new address.
  const [editing, setEditing] = React.useState<string | null | undefined>(undefined);
  const [segmentId, setSegmentId] = React.useState<string | null>(null);
  const [formId, setFormId] = React.useState<string | null>(null);
  const formOpened = React.useCallback(() => setFormId(null), []);

  const searchStr = useRouterState({ select: (s) => s.location.searchStr });
  React.useEffect(() => {
    const params = new URLSearchParams(searchStr);
    const address = params.get("address");
    const wanted = params.get("tab");
    if (wanted === "templates" || wanted === "mailings") setTab(wanted);
    const form = params.get("form");
    if (address) { setTab("addresses"); setEditing(address); }
    if (form) { setTab("forms"); setFormId(form); }
  }, [searchStr]);

  return (
    <div className="sd-marketing flex min-h-0 w-full flex-1 flex-col gap-5">
      <header className="flex flex-wrap items-end justify-between gap-3">
        <div className="space-y-1">
          <h1 className="text-display-md font-semibold text-foreground">Marketing</h1>
          <p className="max-w-2xl text-sm text-muted-foreground">
            Your mailing list, separate from contacts and companies. Group addresses, design and send mailings, and see
            who answered or unsubscribed.
          </p>
        </div>
        <div className="flex gap-2">
          <Button variant="outline" onClick={() => setImporting(true)}><Upload className="mr-1.5 h-4 w-4" /> Import CSV</Button>
          <Button onClick={() => setEditing(null)}><UserPlus className="mr-1.5 h-4 w-4" /> New address</Button>
        </div>
      </header>

      <ViewTabs
        ariaLabel="Marketing"
        value={tab}
        onChange={(id) => setTab(id as Tab)}
        tabs={[
          { id: "addresses", label: "Addresses", icon: Mailbox },
          { id: "mailings", label: "Mailings", icon: Send, count: status?.paused },
          { id: "templates", label: "Templates", icon: LayoutTemplate },
          { id: "forms", label: "Sign-up forms", icon: ClipboardPen },
          { id: "review", label: "To review", icon: Inbox, count: status?.review },
          { id: "segments", label: "Segments", icon: Filter },
          { id: "tags", label: "Tags", icon: Tag },
          { id: "categories", label: "Mail categories", icon: Tags },
          { id: "exclusions", label: "Unsubscribed and blocked", icon: Ban },
        ]}
      />

      {tab === "addresses" && <AddressesTab segmentId={segmentId} onSegmentChange={setSegmentId} onOpen={setEditing} />}
      {tab === "mailings" && <MailingsTab />}
      {tab === "templates" && <TemplatesTab />}
      {tab === "forms" && <FormsTab openId={formId} onOpened={formOpened} />}
      {tab === "review" && <ReviewTab />}
      {tab === "segments" && <SegmentsTab onShowAddresses={(id) => { setSegmentId(id); setTab("addresses"); }} />}
      {tab === "tags" && <TagsTab />}
      {tab === "categories" && <CategoriesTab />}
      {tab === "exclusions" && <ExclusionsTab />}

      {importing && <ImportDialog onClose={() => setImporting(false)} />}
      {editing !== undefined && <AddressDialog key={editing ?? "new"} id={editing} onClose={() => setEditing(undefined)} />}
    </div>
  );
}
