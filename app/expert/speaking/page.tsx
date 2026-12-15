'use client';

import Link from 'next/link';
import { BarChart3, ClipboardList, Mic } from 'lucide-react';
import { Card } from '@/components/ui/card';
import { ExpertRouteHero, ExpertRouteWorkspace } from '@/components/domain/expert-route-surface';

type HubCard = {
  href: string;
  title: string;
  description: string;
  linkLabel: string;
  icon: React.ReactNode;
};

const hubCards: HubCard[] = [
  {
    href: '/expert/speaking/queue',
    title: 'Review queue',
    description: 'Pick up submitted Speaking sessions and claim one to open its scoring workspace.',
    linkLabel: 'Open review queue',
    icon: <ClipboardList className="h-5 w-5 text-primary" aria-hidden="true" />,
  },
  {
    href: '/expert/speaking/moderation',
    title: 'Moderation',
    description: 'Resolve double-marked Speaking sessions and request reattempts when needed.',
    linkLabel: 'Open moderation',
    icon: <BarChart3 className="h-5 w-5 text-primary" aria-hidden="true" />,
  },
];

export default function ExpertSpeakingPage() {
  return (
    <ExpertRouteWorkspace>
      <ExpertRouteHero
        eyebrow="Expert speaking portal"
        title="Speaking workflow hub"
        description="Move from queue to assessment to moderation in one place. Live rooms are entered from their session, not from here."
        icon={Mic}
      />

      <section className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {hubCards.map((card) => (
          <Card key={card.title} className="h-full overflow-hidden">
            <Link href={card.href} className="flex h-full flex-col gap-3 p-5 hover:bg-primary/5">
              <span className="inline-flex h-10 w-10 items-center justify-center rounded-2xl bg-primary/10">
                {card.icon}
              </span>
              <div>
                <h2 className="text-base font-semibold text-navy">{card.title}</h2>
                <p className="mt-2 text-sm leading-relaxed text-muted">{card.description}</p>
              </div>
              <span className="text-sm font-semibold text-primary">{card.linkLabel} <span aria-hidden="true">→</span></span>
            </Link>
          </Card>
        ))}
      </section>
    </ExpertRouteWorkspace>
  );
}
