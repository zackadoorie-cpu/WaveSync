#include "dsp/dynamics.h"
#include <vector>
#include <iostream>
#include <limits>
using namespace wavesync::dsp;
void check(bool ok,const char* msg){if(!ok)throw std::runtime_error(msg);}
int main(){try{
    for(unsigned rate:{8000u,44100u,48000u,96000u}){
        Dynamics d;std::vector<float>a{.02f,-.1f,1.3f,0},orig=a;
        d.configure(rate,2,0);d.process(a.data(),2);check(a==orig,"exact bypass");
        d.configure(rate,1,2);std::vector<float> quiet(rate,.01f);d.process(quiet.data(),quiet.size());check(quiet.back()==.01f,"quiet unity");
        d.configure(rate,1,1);std::vector<float> gentle(rate,.8f);d.process(gentle.data(),gentle.size());
        d.configure(rate,1,2);std::vector<float> night(rate,.8f);d.process(night.data(),night.size());
        check(gentle.back()<.47f&&gentle.back()>.43f,"gentle steady gain");
        check(night.back()<.14f&&night.back()>.10f,"night steady gain");
        check(night[0]>night.back(),"attack");
        std::vector<float> recovery(rate,.01f);d.process(recovery.data(),recovery.size());check(recovery[0]<recovery.back()&&recovery.back()>.0099f,"release");
        d.configure(rate,2,2);std::vector<float> stereo(rate*2);
        for(unsigned i=0;i<rate;++i){stereo[2*i]=.8f;stereo[2*i+1]=-.4f;}
        d.process(stereo.data(),rate);check(std::abs(stereo.back()*2+stereo[stereo.size()-2])<1e-6,"linked channels");
        d.reset();std::vector<float> reset(4,.01f);d.process(reset.data(),2);check(reset[0]==.01f,"reset");
        d.configure(rate,1,2);std::vector<float> p(2048);for(size_t i=0;i<p.size();++i)p[i]=float(std::sin(i*.12));auto q=p;
        d.process(p.data(),p.size());d.reset();d.process(q.data(),53);d.process(q.data()+53,q.size()-53);check(p==q,"block continuity");
        for(size_t i=0;i<p.size();++i)check(std::abs(p[i])<=std::abs(std::sin(i*.12))+1e-6,"never boosts");
        float nan=std::numeric_limits<float>::quiet_NaN();d.process(&nan,1);check(nan==0,"nonfinite");
    }
    try{Dynamics d;d.configure(48000,2,3);throw std::runtime_error("invalid accepted");}catch(const std::invalid_argument&){}
    std::cout<<"Dynamics checks passed\n";
}catch(const std::exception&e){std::cerr<<e.what()<<"\n";return 1;}}
