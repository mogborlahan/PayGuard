import { useEffect, useMemo, useRef } from 'react';
import type { Chart as ChartType, ChartConfiguration } from 'chart.js';
import type { DashboardTrendPoint } from '../lib/types';

const FONT = 'Comfortaa, "Comfortaa Local", sans-serif';
const PALETTE = {
  transactions: '#60a5fa',
  newUsers: '#22c55e',
  disputes: '#f87171',
  muted: '#8899b4',
  grid: 'rgba(136, 153, 180, 0.10)',
};

function dayKey(date: Date): string {
  return date.toISOString().slice(0, 10);
}

function fillMissingDays(points: DashboardTrendPoint[], days: number): DashboardTrendPoint[] {
  const byDay = new Map(points.map((point) => [point.date.slice(0, 10), point]));
  const today = new Date();
  today.setUTCHours(0, 0, 0, 0);

  return Array.from({ length: days }, (_, index) => {
    const date = new Date(today);
    date.setUTCDate(today.getUTCDate() - (days - 1 - index));
    const key = dayKey(date);
    return byDay.get(key) ?? { date: key, transactions: 0, volume: 0, newUsers: 0, disputes: 0 };
  });
}

function parseDay(iso: string): Date {
  return new Date(`${iso}T00:00:00Z`);
}

function formatAxisDate(iso: string, days: number): string {
  const date = parseDay(iso);
  return days <= 7
    ? date.toLocaleDateString(undefined, { weekday: 'short', timeZone: 'UTC' })
    : date.toLocaleDateString(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' });
}

function formatTooltipDate(iso: string): string {
  return parseDay(iso).toLocaleDateString(undefined, {
    weekday: 'short',
    month: 'short',
    day: 'numeric',
    timeZone: 'UTC',
  });
}

export default function TrendChart({ points, days }: { points: DashboardTrendPoint[]; days: number }) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const series = useMemo(() => fillMissingDays(points, days), [points, days]);

  const totals = series.reduce(
    (acc, point) => ({
      transactions: acc.transactions + point.transactions,
      newUsers: acc.newUsers + point.newUsers,
      disputes: acc.disputes + point.disputes,
    }),
    { transactions: 0, newUsers: 0, disputes: 0 },
  );

  const ariaLabel = `Last ${days} days: ${totals.transactions.toLocaleString()} transactions, ${totals.newUsers.toLocaleString()} new users, ${totals.disputes.toLocaleString()} disputes.`;

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;

    const reduceMotion = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false;
    const labels = series.map((point) => point.date);
    const config: ChartConfiguration<'line'> = {
      type: 'line',
      data: {
        labels,
        datasets: [
          {
            label: 'Transactions',
            data: series.map((point) => point.transactions),
            borderColor: PALETTE.transactions,
            backgroundColor: 'rgba(96, 165, 250, 0.12)',
            fill: 'origin',
            tension: 0.35,
            borderWidth: 2,
            pointRadius: 0,
            pointHoverRadius: 4,
            pointHitRadius: 12,
            pointBackgroundColor: PALETTE.transactions,
            spanGaps: true,
          },
          {
            label: 'New users',
            data: series.map((point) => point.newUsers),
            borderColor: PALETTE.newUsers,
            borderWidth: 2,
            pointRadius: 0,
            pointHoverRadius: 4,
            pointHitRadius: 12,
            pointBackgroundColor: PALETTE.newUsers,
            spanGaps: true,
          },
          {
            label: 'Disputes',
            data: series.map((point) => point.disputes),
            borderColor: PALETTE.disputes,
            borderWidth: 2,
            pointRadius: 0,
            pointHoverRadius: 4,
            pointHitRadius: 12,
            pointBackgroundColor: PALETTE.disputes,
            spanGaps: true,
          },
        ],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: reduceMotion ? false : { duration: 520, easing: 'easeOutQuart' },
        interaction: { mode: 'index', intersect: false },
        plugins: {
          legend: {
            position: 'bottom',
            align: 'start',
            labels: {
              color: PALETTE.muted,
              usePointStyle: true,
              pointStyle: 'circle',
              boxWidth: 6,
              boxHeight: 6,
              padding: 18,
              font: { family: FONT, size: 11, weight: 600 },
            },
          },
          tooltip: {
            backgroundColor: '#0f1525',
            borderColor: '#2a3a5c',
            borderWidth: 1,
            titleColor: '#f0f4fc',
            bodyColor: '#c5d0e3',
            padding: 10,
            displayColors: true,
            boxWidth: 7,
            boxHeight: 7,
            titleFont: { family: FONT, size: 12, weight: 600 },
            bodyFont: { family: FONT, size: 11 },
            callbacks: {
              title: (items) => formatTooltipDate(labels[items[0]?.dataIndex ?? 0]),
            },
          },
        },
        scales: {
          x: {
            grid: { display: false },
            border: { display: false },
            ticks: {
              color: '#7a8ba8',
              maxRotation: 0,
              autoSkip: true,
              maxTicksLimit: days <= 7 ? 7 : days <= 30 ? 8 : 10,
              font: { family: FONT, size: 11 },
              callback: (value) => formatAxisDate(String(value), days),
            },
          },
          y: {
            beginAtZero: true,
            grid: { color: PALETTE.grid },
            border: { display: false },
            ticks: {
              color: '#7a8ba8',
              precision: 0,
              font: { family: FONT, size: 11 },
            },
          },
        },
      },
    };

    let cancelled = false;
    let chart: ChartType | null = null;

    void import('chart.js').then(({ Chart, registerables }) => {
      if (cancelled) return;
      Chart.register(...registerables);
      chart = new Chart(canvas, config);
    }).catch(() => {
      /* keep the chart area empty rather than breaking the dashboard */
    });

    return () => {
      cancelled = true;
      chart?.destroy();
    };
  }, [days, series]);

  return (
    <div className="chart-canvas-wrapper">
      <canvas ref={canvasRef} role="img" aria-label={ariaLabel} />
    </div>
  );
}
