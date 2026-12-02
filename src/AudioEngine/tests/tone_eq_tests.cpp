#include "dsp/tone_eq.h"
#include <cmath>
#include <iostream>
#include <vector>
#include <limits>
using namespace wavesync::dsp;
void check(bool ok,const char* why){if(!ok)throw std::runtime_error(why);}
double rms(unsigned rate,double hz,ToneSettings s){
    ToneEq eq;eq.configure(rate,1,s);std::vector<float> a(rate);
    for(unsigned i=0;i<rate;++i)a[i]=float(.2*std::sin(2*std::numbers::pi*hz*i/rate));
    eq.process(a.data(),a.size());double sum=0;
    for(unsigned i=rate/2;i<rate;++i)sum+=a[i]*a[i];
    return std::sqrt(sum/(rate/2));
}
int main(){try{
    for(int b=-6;b<=6;++b)for(int m=-6;m<=6;++m)for(int t=-6;t<=6;++t)for(bool on:{false,true}){
        ToneSettings s{b,m,t,on};auto r=ToneSettings::unpack(s.pack());check(r.bass==b&&r.mid==m&&r.treble==t&&r.enabled==on,"atomic encoding");
    }
    ToneEq e;std::vector<float>a{.1f,-.3f,1.1f,0},orig=a;
    e.configure(48000,2,{6,-6,3,false});e.process(a.data(),2);check(a==orig,"disabled exact bypass");
    e.configure(48000,2,{0,0,0,true});e.process(a.data(),2);check(a==orig,"flat exact bypass");
    for(unsigned rate:{8000u,44100u,48000u,96000u}){
        check(rms(rate,120,{-6,0,0,true})/rms(rate,120,{})<.52,"bass cut");
        check(rms(rate,1000,{0,-6,0,true})/rms(rate,1000,{})<.52,"mid cut");
        double high=std::min(6000.0,rate*.4);
        check(rms(rate,high,{0,0,-6,true})/rms(rate,high,{})<.52,"treble cut");
        check(rms(rate,1000,{0,6,0,true})/rms(rate,1000,{})<1.02,"boost reserves headroom");
        check(rms(rate,120,{0,6,0,true})<rms(rate,1000,{0,6,0,true})*.65,"relative boost");
    }
    e.configure(48000,2,{3,-2,4,true});std::vector<float> v(2048);v[0]=1; e.process(v.data(),1024);
    for(size_t i=1;i<v.size();i+=2)check(v[i]==0,"channel isolation");
    e.reset(); std::vector<float> z(200,0);e.process(z.data(),100);for(float s:z)check(s==0,"reset");
    e.configure(48000,1,{2,-3,4,true});std::vector<float> p(1000);for(size_t i=0;i<p.size();++i)p[i]=float(std::sin(i*.08));auto q=p;
    e.process(p.data(),p.size());e.reset();e.process(q.data(),31);e.process(q.data()+31,q.size()-31);check(p==q,"block continuity");
    std::cout<<"Tone EQ checks passed\n";
}catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}}
