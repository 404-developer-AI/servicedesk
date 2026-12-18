import * as React from "react";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { cn } from "@/lib/utils";
import type { MarketingBrand } from "@/lib/marketing-api";
import type { MailAiTask, MailContent } from "@/lib/marketing-templates-api";
import { AiDesigner } from "./AiDesigner";
import { AiTexts } from "./AiTexts";
import { Choice } from "./BlockFields";

const TASKS: { value: MailAiTask | "design"; label: string }[] = [
  { value: "design", label: "Design a mail" },
  { value: "improve", label: "Improve texts" },
  { value: "shorten", label: "Shorten" },
  { value: "translate", label: "Translate" },
  { value: "subjects", label: "Subject ideas" },
];

/// AI help: a whole mail, or only its texts. Nothing changes until the user
/// accepts it.
export function AiDialog({ content, brand, onApply, onClose }: {
  content: MailContent;
  brand: MarketingBrand | undefined;
  onApply: (next: MailContent) => void;
  onClose: () => void;
}) {
  const [task, setTask] = React.useState<MailAiTask | "design">("design");
  const accept = (next: MailContent) => { onApply(next); onClose(); };
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      {/* A click beside the dialog must not throw away a design that took a minute. */}
      <DialogContent onInteractOutside={(e) => e.preventDefault()}
        className={cn("flex max-h-[92vh] flex-col", task === "design" ? "h-[92vh] max-w-6xl" : "max-w-2xl")}>
        <DialogHeader>
          <DialogTitle>AI help</DialogTitle>
          <DialogDescription>
            Only this mail and what you give here go to the AI, never addresses or names from your list. You decide what is used.
          </DialogDescription>
        </DialogHeader>
        <Choice label="What should the AI do?" hideLabel value={task} options={TASKS} onChange={setTask} />
        {/* Stays in place behind the other tasks, so a design is not lost. */}
        <div className={task === "design" ? "contents" : "hidden"}>
          <AiDesigner content={content} brand={brand} onAccept={accept} onClose={onClose} />
        </div>
        {task !== "design" && <AiTexts key={task} task={task} content={content} onAccept={accept} onClose={onClose} />}
      </DialogContent>
    </Dialog>
  );
}
