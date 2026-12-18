import {
  Calendar, Check, Clock, Cloud, FileText, Gift, Globe, Info, Lock, Mail, MapPin, MessageCircle, Monitor, Phone, RefreshCw, Search, Server,
  ShieldCheck, TrendingUp, TriangleAlert, Users, Wifi, Wrench, Zap, type LucideIcon,
} from "lucide-react";

/// The icons a mail can show. The server has the same ones as images
/// (MarketingIcons.cs, made by scripts/generate-mail-icons.mjs).
export const MAIL_ICONS: Record<string, { icon: LucideIcon; label: string }> = {
  calendar: { icon: Calendar, label: "Calendar" },
  clock: { icon: Clock, label: "Clock" },
  check: { icon: Check, label: "Check mark" },
  "triangle-alert": { icon: TriangleAlert, label: "Warning" },
  "shield-check": { icon: ShieldCheck, label: "Security" },
  info: { icon: Info, label: "Information" },
  phone: { icon: Phone, label: "Phone" },
  mail: { icon: Mail, label: "Mail" },
  globe: { icon: Globe, label: "Internet" },
  server: { icon: Server, label: "Server" },
  wifi: { icon: Wifi, label: "Wi-Fi" },
  search: { icon: Search, label: "Search" },
  wrench: { icon: Wrench, label: "Maintenance" },
  users: { icon: Users, label: "People" },
  "file-text": { icon: FileText, label: "Document" },
  lock: { icon: Lock, label: "Lock" },
  cloud: { icon: Cloud, label: "Cloud" },
  monitor: { icon: Monitor, label: "Computer" },
  "refresh-cw": { icon: RefreshCw, label: "Update" },
  "message-circle": { icon: MessageCircle, label: "Message" },
  "map-pin": { icon: MapPin, label: "Location" },
  gift: { icon: Gift, label: "Gift" },
  "trending-up": { icon: TrendingUp, label: "Growth" },
  zap: { icon: Zap, label: "Power" },
};
