import { Head, Link, usePage } from '@inertiajs/react';

import AppLayout from '../layouts/AppLayout';
import type { SharedProps } from '../types';

export default function Welcome({ frameworkVersion }: { frameworkVersion: string }) {
    const { user } = usePage<SharedProps>().props;
    return (
        <AppLayout>
            <Head title="Chirper" />
            <section className="rounded-xl border border-stone-200 bg-white p-8 shadow-sm">
                <h1 className="text-2xl font-semibold">Chirper</h1>
                <p className="mt-2 text-stone-600">Share a short message with everyone on the feed.</p>
                <Link
                    href={user ? '/chirps' : '/register'}
                    className="mt-6 inline-block rounded-md bg-stone-900 px-4 py-2 text-sm font-medium text-white hover:bg-stone-700"
                >
                    {user ? 'Open the feed' : 'Create an account'}
                </Link>
                <p className="mt-8 text-sm text-stone-500">ASP.NET Core MVC {frameworkVersion}</p>
            </section>
        </AppLayout>
    );
}
